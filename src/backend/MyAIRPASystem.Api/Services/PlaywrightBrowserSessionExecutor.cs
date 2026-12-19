using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace MyAIRPASystem.Api.Services;

public sealed class PlaywrightBrowserSessionExecutor : IBrowserSessionExecutor, IAsyncDisposable
{
    private static readonly Regex SensitiveFieldPattern = new(
        "(password|passcode|pin|otp|one.?time|captcha|secret|token|certificate|private.?key|密码|验证码|私钥)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);
    private readonly IConfiguration _configuration;
    private readonly ILogger<PlaywrightBrowserSessionExecutor> _logger;
    private readonly HashSet<string> _allowedHosts;
    private readonly ConcurrentDictionary<(Guid TenantId, Guid TaskId), BrowserSession> _sessions = new();
    private readonly SemaphoreSlim _browserLock = new(1, 1);
    private IPlaywright? _playwright;
    private IBrowser? _browser;

    public PlaywrightBrowserSessionExecutor(IConfiguration configuration, ILogger<PlaywrightBrowserSessionExecutor> logger)
    {
        _configuration = configuration;
        _logger = logger;
        _allowedHosts = (configuration.GetSection("Browser:AllowedHosts").Get<string[]>() ?? [])
            .Where(x => !string.IsNullOrWhiteSpace(x))
            .Select(x => x.Trim().ToLowerInvariant())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public async Task<BrowserObservation> ObserveAsync(Guid tenantId, Guid taskId, CancellationToken cancellationToken)
    {
        var session = await GetSessionAsync(tenantId, taskId, cancellationToken);
        var title = await session.Page.TitleAsync();
        var body = "";
        try { body = await session.Page.Locator("body").InnerTextAsync(new LocatorInnerTextOptions { Timeout = 5000 }); }
        catch (PlaywrightException ex) { _logger.LogDebug(ex, "Could not read browser body for task {TaskId}", taskId); }
        var screenshot = await CaptureScreenshotAsync(tenantId, taskId, session.Page, cancellationToken);
        return new BrowserObservation(session.Page.Url, title, body.Length > 6000 ? body[..6000] : body, screenshot);
    }

    public async Task<BrowserActionResult> ActAsync(Guid tenantId, Guid taskId, BrowserAction action, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(action.Action) || action.Target.Length > 2000)
            return new BrowserActionResult(false, null, "InvalidAction");
        var session = await GetSessionAsync(tenantId, taskId, cancellationToken);
        try
        {
            switch (action.Action.Trim().ToLowerInvariant())
            {
                case "navigate":
                    if (!IsAllowedUrl(action.Target)) return new BrowserActionResult(false, null, "HostNotAllowed");
                    await session.Page.GotoAsync(action.Target, new PageGotoOptions { WaitUntil = WaitUntilState.DOMContentLoaded, Timeout = 30000 });
                    break;

                case "observe":
                    return new BrowserActionResult(true, (await ObserveAsync(tenantId, taskId, cancellationToken)).ScreenshotReference);

                case "screenshot":
                    return new BrowserActionResult(true, await CaptureScreenshotAsync(tenantId, taskId, session.Page, cancellationToken));

                case "fill":
                {
                    if (string.IsNullOrWhiteSpace(action.Value) || action.Value.Length > 2000)
                        return new BrowserActionResult(false, null, "InvalidValue");
                    var locator = session.Page.Locator(action.Target).First;
                    var metadata = await GetElementMetadataAsync(locator);
                    if (SensitiveFieldPattern.IsMatch(metadata)) return new BrowserActionResult(false, null, "SensitiveFieldBlocked");
                    await locator.FillAsync(action.Value, new LocatorFillOptions { Timeout = 10000 });
                    break;
                }

                case "click":
                case "submit":
                {
                    var locator = session.Page.Locator(action.Target).First;
                    var metadata = await GetElementMetadataAsync(locator);
                    var isSubmit = metadata.Contains("type=submit", StringComparison.OrdinalIgnoreCase) ||
                                   (metadata.Contains("tag=BUTTON", StringComparison.OrdinalIgnoreCase) && !metadata.Contains("type=button", StringComparison.OrdinalIgnoreCase)) ||
                                   metadata.Contains("role=submit", StringComparison.OrdinalIgnoreCase);
                    if ((action.Action.Equals("submit", StringComparison.OrdinalIgnoreCase) || isSubmit) && !action.Approved)
                        return new BrowserActionResult(false, null, "ApprovalRequired");
                    await locator.ClickAsync(new LocatorClickOptions { Timeout = 10000 });
                    break;
                }

                default:
                    return new BrowserActionResult(false, null, "UnsupportedAction");
            }
            return new BrowserActionResult(true, await CaptureScreenshotAsync(tenantId, taskId, session.Page, cancellationToken));
        }
        catch (PlaywrightException ex)
        {
            _logger.LogWarning("Browser action {Action} failed for task {TaskId}: {Error}", action.Action, taskId, ex.GetType().Name);
            return new BrowserActionResult(false, null, "BrowserActionFailed");
        }
    }

    public async Task<bool> VerifyAsync(Guid tenantId, Guid taskId, string expectedOutcome, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(expectedOutcome)) return false;
        var session = await GetSessionAsync(tenantId, taskId, cancellationToken);
        try
        {
            var body = await session.Page.Locator("body").InnerTextAsync(new LocatorInnerTextOptions { Timeout = 5000 });
            return body.Contains(expectedOutcome, StringComparison.OrdinalIgnoreCase);
        }
        catch (PlaywrightException) { return false; }
    }

    public async Task CloseAsync(Guid tenantId, Guid taskId, CancellationToken cancellationToken)
    {
        if (_sessions.TryRemove((tenantId, taskId), out var session))
        {
            try { await session.Context.CloseAsync(); }
            catch (PlaywrightException ex) { _logger.LogDebug(ex, "Browser context close failed for task {TaskId}", taskId); }
        }
    }

    private async Task<BrowserSession> GetSessionAsync(Guid tenantId, Guid taskId, CancellationToken ct)
    {
        var key = (tenantId, taskId);
        if (_sessions.TryGetValue(key, out var existing))
        {
            if (_browser?.IsConnected == true) return existing;
            await CloseAsync(tenantId, taskId, ct);
        }
        var browser = await GetBrowserAsync(ct);
        var context = await browser.NewContextAsync(new BrowserNewContextOptions { AcceptDownloads = true, Locale = "zh-CN" });
        await context.RouteAsync("**/*", async route =>
        {
            if (IsAllowedUrl(route.Request.Url)) await route.ContinueAsync();
            else await route.AbortAsync();
        });
        var page = await context.NewPageAsync();
        var created = new BrowserSession(context, page);
        if (_sessions.TryAdd(key, created)) return created;
        await context.CloseAsync();
        return _sessions[key];
    }

    private async Task<IBrowser> GetBrowserAsync(CancellationToken ct)
    {
        if (_browser is not null && _browser.IsConnected) return _browser;
        await _browserLock.WaitAsync(ct);
        try
        {
            if (_browser is not null && _browser.IsConnected) return _browser;
            _playwright ??= await Playwright.CreateAsync();
            _browser = await _playwright.Chromium.LaunchAsync(new BrowserTypeLaunchOptions
            {
                Headless = _configuration.GetValue("Browser:Headless", true)
            });
            return _browser;
        }
        finally { _browserLock.Release(); }
    }

    private bool IsAllowedUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)) return false;
        if (uri.Scheme != Uri.UriSchemeHttps && !(uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback)) return false;
        return _allowedHosts.Contains(uri.Host);
    }

    private static async Task<string> GetElementMetadataAsync(ILocator locator) =>
        await locator.EvaluateAsync<string>("el => ['tag=' + el.tagName, 'type=' + (el.getAttribute('type') || ''), 'name=' + (el.getAttribute('name') || ''), 'autocomplete=' + (el.getAttribute('autocomplete') || ''), 'aria=' + (el.getAttribute('aria-label') || ''), 'id=' + (el.id || ''), 'value=' + (el.getAttribute('value') || ''), 'role=' + (el.getAttribute('role') || ''), 'text=' + ((el.innerText || '').slice(0, 120))].join(' ')");

    private async Task<string?> CaptureScreenshotAsync(Guid tenantId, Guid taskId, IPage page, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        var root = Path.GetFullPath(_configuration["Browser:ArtifactsPath"] ?? "artifacts/browser");
        var directory = Path.Combine(root, tenantId.ToString("N"), taskId.ToString("N"));
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, $"{DateTime.UtcNow:yyyyMMddTHHmmssfffZ}.png");
        await page.ScreenshotAsync(new PageScreenshotOptions { Path = file, FullPage = true });
        return Path.GetRelativePath(root, file).Replace('\\', '/');
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var pair in _sessions.ToArray())
            await CloseAsync(pair.Key.TenantId, pair.Key.TaskId, CancellationToken.None);
        if (_browser is not null) await _browser.CloseAsync();
        _playwright?.Dispose();
        _browserLock.Dispose();
    }

    private sealed record BrowserSession(IBrowserContext Context, IPage Page);
}
