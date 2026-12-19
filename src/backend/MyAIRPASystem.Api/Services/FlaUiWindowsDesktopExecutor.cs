#if WINDOWS
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using FlaUI.Core;
using FlaUI.Core.AutomationElements;
using FlaUI.Core.Definitions;
using FlaUI.UIA3;

namespace MyAIRPASystem.Api.Services;

public sealed class FlaUiWindowsDesktopExecutor : IWindowsDesktopExecutor, IDisposable
{
    private static readonly Regex SensitivePattern = new("(password|passcode|pin|otp|captcha|secret|token|certificate|private.?key|密码|验证码|私钥)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private static readonly Regex RiskyPattern = new("(submit|delete|remove|payment|confirm|approve|save|apply|撤销|删除|付款|支付|确认|提交|申报|保存|修改|清空|重置)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly HashSet<string> _allowedProcesses;
    private readonly HashSet<string> _allowedProcessPaths;
    private readonly ConcurrentDictionary<(Guid TenantId, Guid TaskId), DesktopSession> _sessions = new();

    public FlaUiWindowsDesktopExecutor(IConfiguration configuration)
    {
        _allowedProcesses = (configuration.GetSection("Desktop:AllowedProcessNames").Get<string[]>() ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => Path.GetFileNameWithoutExtension(x.Trim()))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        _allowedProcessPaths = (configuration.GetSection("Desktop:AllowedProcessPaths").Get<string[]>() ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(Path.GetFullPath)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public Task<DesktopObservation> ObserveAsync(Guid tenantId, Guid taskId, string processName, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var session = GetSession(tenantId, taskId, processName);
        var items = session.Window.FindAllDescendants()
            .Take(160)
            .Select(x => $"{x.ControlType}: {x.Name} [{x.AutomationId}]")
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .ToArray();
        return Task.FromResult(new DesktopObservation(processName, session.Window.Title, string.Join("\n", items)));
    }

    public Task<DesktopActionResult> ActAsync(Guid tenantId, Guid taskId, DesktopAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var session = GetSession(tenantId, taskId, action.ProcessName);
        if (action.Action.Equals("observe", StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(new DesktopActionResult(true));
        var element = FindElement(session.Window, action.Target);
        if (element is null) return Task.FromResult(new DesktopActionResult(false, "ElementNotFound"));
        var metadata = $"{element.Name} {element.AutomationId} {element.ControlType}";
        if (action.Action.Equals("fill", StringComparison.OrdinalIgnoreCase))
        {
            if (element.Properties.IsPassword.ValueOrDefault || SensitivePattern.IsMatch(metadata))
                return Task.FromResult(new DesktopActionResult(false, "SensitiveFieldBlocked"));
            if (string.IsNullOrEmpty(action.Value) || action.Value.Length > 2000)
                return Task.FromResult(new DesktopActionResult(false, "InvalidValue"));
            element.AsTextBox().Enter(action.Value);
            return Task.FromResult(new DesktopActionResult(true));
        }
        if (action.Action.Equals("click", StringComparison.OrdinalIgnoreCase) || action.Action.Equals("submit", StringComparison.OrdinalIgnoreCase))
        {
            var risky = element.ControlType == ControlType.Button || RiskyPattern.IsMatch(metadata);
            if ((action.Action.Equals("submit", StringComparison.OrdinalIgnoreCase) || risky && RiskyPattern.IsMatch(metadata)) && !action.Approved)
                return Task.FromResult(new DesktopActionResult(false, "ApprovalRequired"));
            element.AsButton().Invoke();
            return Task.FromResult(new DesktopActionResult(true));
        }
        return Task.FromResult(new DesktopActionResult(false, "UnsupportedAction"));
    }

    public Task<bool> VerifyAsync(Guid tenantId, Guid taskId, string processName, string expectedOutcome, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var observation = ObserveAsync(tenantId, taskId, processName, cancellationToken).GetAwaiter().GetResult();
        return Task.FromResult(observation.TextSummary.Contains(expectedOutcome, StringComparison.OrdinalIgnoreCase) ||
                               observation.WindowTitle.Contains(expectedOutcome, StringComparison.OrdinalIgnoreCase));
    }

    public Task CloseAsync(Guid tenantId, Guid taskId, CancellationToken cancellationToken)
    {
        if (_sessions.TryRemove((tenantId, taskId), out var session))
        {
            session.Automation.Dispose();
            session.Process.Dispose();
        }
        return Task.CompletedTask;
    }

    private DesktopSession GetSession(Guid tenantId, Guid taskId, string processName)
    {
        if (!_allowedProcesses.Contains(Path.GetFileNameWithoutExtension(processName)))
            throw new InvalidOperationException("目标进程不在 Desktop:AllowedProcessNames 白名单中。");
        var key = (tenantId, taskId);
        if (_sessions.TryGetValue(key, out var existing)) return existing;
        if (_allowedProcessPaths.Count == 0)
            throw new InvalidOperationException("Desktop:AllowedProcessPaths 必须配置目标可执行文件的绝对路径。");
        var processes = Process.GetProcessesByName(Path.GetFileNameWithoutExtension(processName))
            .Where(x => !x.HasExited && x.MainWindowHandle != IntPtr.Zero).ToArray();
        if (processes.Length == 0) throw new InvalidOperationException("白名单目标进程未运行或没有可访问的主窗口。");
        if (processes.Length > 1)
        {
            foreach (var item in processes) item.Dispose();
            throw new InvalidOperationException("发现多个同名目标进程，请先关闭多余实例以避免误操作。");
        }
        var process = processes[0];
        var executablePath = process.MainModule?.FileName;
        if (string.IsNullOrWhiteSpace(executablePath) || !_allowedProcessPaths.Contains(Path.GetFullPath(executablePath)))
        {
            process.Dispose();
            throw new InvalidOperationException("目标进程的可执行文件路径不在 Desktop:AllowedProcessPaths 白名单中。");
        }
        var automation = new UIA3Automation();
        try
        {
            var application = Application.Attach(process.Id);
            var window = application.GetMainWindow(automation);
            if (window is null) throw new InvalidOperationException("无法获取目标进程主窗口。");
            var session = new DesktopSession(process, automation, window);
            if (_sessions.TryAdd(key, session)) return session;
            automation.Dispose();
            process.Dispose();
            return _sessions[key];
        }
        catch
        {
            automation.Dispose();
            process.Dispose();
            throw;
        }
    }

    private static AutomationElement? FindElement(Window window, string target)
    {
        if (string.IsNullOrWhiteSpace(target) || target.Length > 256) return null;
        return window.FindFirstDescendant(cf => cf.ByAutomationId(target)) ??
               window.FindFirstDescendant(cf => cf.ByName(target));
    }

    public void Dispose()
    {
        foreach (var session in _sessions.Values)
        {
            session.Automation.Dispose();
            session.Process.Dispose();
        }
        _sessions.Clear();
    }

    private sealed record DesktopSession(Process Process, UIA3Automation Automation, Window Window);
}
#endif
