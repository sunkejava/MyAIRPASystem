<script setup lang="ts">
import { ref, onMounted } from 'vue'
import { Mic, Bot, Building2, Workflow, ShieldCheck, ClipboardList, Download, Search, Plus, Activity } from 'lucide-vue-next'

type Task = { id: string; instruction: string; status: string; createdAt: string; traceId: string }
const active = ref('overview')
const tasks = ref<Task[]>([])
const instruction = ref('')
const tenantId = ref('')
const companyId = ref('')
const api = import.meta.env.VITE_API_BASE_URL || 'http://localhost:5000'
async function loadTasks() {
  try { const r = await fetch(`${api}/api/v1/tasks`); if (r.ok) tasks.value = await r.json() } catch { /* API may not be running yet */ }
}
async function dispatch() {
  if (!instruction.value.trim() || !tenantId.value || !companyId.value) return
  const r = await fetch(`${api}/api/v1/tasks`, { method: 'POST', headers: { 'Content-Type': 'application/json' }, body: JSON.stringify({ tenantId: tenantId.value, companyId: companyId.value, instruction: instruction.value, inputMode: 'Text' }) })
  if (r.ok) { instruction.value = ''; await loadTasks() }
}
onMounted(loadTasks)
</script>

<template>
  <div class="shell">
    <aside class="sidebar">
      <div class="brand"><div class="brand-icon"><Bot :size="22"/></div><div><b>MyAIRPA</b><small>智能流程自动化</small></div></div>
      <div class="workspace"><span class="dot"></span> 工作空间 <span class="muted">默认租户</span></div>
      <div class="nav-label">工作台</div>
      <button :class="{selected:active==='overview'}" @click="active='overview'"><Activity/>总览</button>
      <button :class="{selected:active==='tasks'}" @click="active='tasks'"><ClipboardList/>任务中心</button>
      <button :class="{selected:active==='companies'}" @click="active='companies'"><Building2/>企业与系统</button>
      <button :class="{selected:active==='flows'}" @click="active='flows'"><Workflow/>自动化能力</button>
      <button :class="{selected:active==='security'}" @click="active='security'"><ShieldCheck/>认证与安全</button>
      <div class="sidebar-bottom">AI 驱动 · 人机协同 · 全程可审计</div>
    </aside>
    <main class="main">
      <header><div><span class="eyebrow">AUTOMATION COMMAND CENTER</span><h1>智能自动化工作台</h1><p>用自然语言调度企业系统，让重复工作自动完成。</p></div><div class="avatar">AI</div></header>
      <section class="hero">
        <div><span class="pill"><span class="dot"></span> Agent 服务就绪</span><h2>你好，今天有什么任务？</h2><p>描述你想完成的工作，AI 将规划步骤并调用已授权的自动化能力。</p></div>
        <div class="hero-art"><div class="orb orb1"></div><div class="orb orb2"></div><Bot :size="76" stroke-width="1.1"/></div>
      </section>
      <section class="dispatch card">
        <div class="section-heading"><div><span class="eyebrow">NEW AUTOMATION</span><h3>派发新任务</h3></div><span class="hint">支持文本与语音入口</span></div>
        <div class="scope"><label>租户 ID <input v-model="tenantId" placeholder="输入租户 ID"/></label><label>企业 ID <input v-model="companyId" placeholder="输入企业 ID"/></label></div>
        <textarea v-model="instruction" placeholder="例如：登录 A 系统，查询本月社保缴纳记录并下载报表……"></textarea>
        <div class="composer-foot"><span class="hint"><ShieldCheck :size="15"/> 高风险操作将在执行前请求确认</span><div class="actions"><button class="mic" title="语音入口（待接入 ASR）"><Mic :size="17"/></button><button class="primary" :disabled="!instruction.trim() || !tenantId || !companyId" @click="dispatch"><Plus :size="17"/> 派发任务</button></div></div>
      </section>
      <section class="stats">
        <div class="stat card"><span>任务总数</span><b>{{tasks.length}}</b><small>最近 100 条</small></div>
        <div class="stat card"><span>执行中</span><b>0</b><small>实时状态待接入</small></div>
        <div class="stat card"><span>已完成</span><b>0</b><small>等待执行引擎</small></div>
        <div class="stat card"><span>自动化系统</span><b>0</b><small>A / B / C 插件化</small></div>
      </section>
      <section class="card task-panel">
        <div class="section-heading"><div><span class="eyebrow">RECENT ACTIVITY</span><h3>最近任务</h3></div><button class="text-button" @click="loadTasks"><Search :size="15"/>刷新</button></div>
        <div v-if="tasks.length" class="task-list"><div v-for="t in tasks" :key="t.id" class="task-row"><div class="task-icon"><Workflow/></div><div class="task-info"><b>{{t.instruction}}</b><small>{{t.traceId}} · {{new Date(t.createdAt).toLocaleString()}}</small></div><span class="status">{{t.status}}</span></div></div>
        <div v-else class="empty"><div class="empty-icon"><ClipboardList :size="25"/></div><b>还没有自动化任务</b><span>派发第一个任务，开始构建你的自动化工作流。</span></div>
      </section>
      <footer>MyAIRPASystem · Enterprise AI + RPA Platform <span>安全、可控、可追溯</span></footer>
    </main>
  </div>
</template>
