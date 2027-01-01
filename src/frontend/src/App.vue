<script setup lang="ts">
import { computed, onMounted, onUnmounted, ref } from 'vue'
import { HubConnection, HubConnectionBuilder } from '@microsoft/signalr'
import { Activity, Bot, Building2, ClipboardList, LogOut, Plus, RefreshCw, Workflow, ShieldCheck, Mic, Volume2, Sparkles } from 'lucide-vue-next'
type User={userId:string;tenantId:string;email:string;role:string}
type Company={id:string;name:string}
type Task={id:string;instruction:string;status:string;createdAt:string;traceId:string;lastError?:string|null;resultJson?:string|null;attemptCount?:number;maxAttempts?:number}
type System={id:string;name:string;adapterKey:string;enabled:boolean}
type Approval={id:string;taskId:string;reason:string;status:string;createdAt:string}
type Challenge={id:string;type:string;status:string;displayMessage:string;expiresAt:string;createdAt:string}
type Session={familyId:string;createdAt:string;lastRotatedAt:string;expiresAt:string;active:boolean;lastIpAddress:string|null;revokedAt:string|null}
type TenantUser={id:string;email:string;displayName:string;role:string;enabled:boolean;createdAt:string}
type AuditEntry={id:string;action:string;resourceType:string;resourceId:string;ipAddress:string|null;createdAt:string}
const api=import.meta.env.VITE_API_BASE_URL||''
// The refresh credential is held only by the HttpOnly cookie; access JWT is memory-only.
const token=ref('')
const csrfToken=ref('')
let refreshInFlight:Promise<boolean>|null=null
const user=ref<User|null>(null),companies=ref<Company[]>([]),systems=ref<System[]>([]),tasks=ref<Task[]>([]),approvals=ref<Approval[]>([]),challenges=ref<Challenge[]>([]),sessions=ref<Session[]>([]),tenantUsers=ref<TenantUser[]>([]),auditEntries=ref<AuditEntry[]>([])
const email=ref(''),password=ref(''),tenantName=ref(''),displayName=ref(''),companyName=ref(''),newUserEmail=ref(''),newUserName=ref(''),newUserPassword=ref(''),newUserRole=ref('Operator'),auditActionFilter=ref(''),auditResourceFilter=ref(''),auditFromUtc=ref(''),auditToUtc=ref('')
const instruction=ref(''),companyId=ref(''),systemId=ref(''),systemName=ref(''),adapterKey=ref('dry-run'),mode=ref<'login'|'register'>('login'),busy=ref(false),error=ref(''),active=ref('overview')
const ready=computed(()=>!!token.value&&!!user.value)
const selectedTask=ref<Task|null>(null),taskCheckpoints=ref<any[]>([]),taskArtifacts=ref<any[]>([])
const recording=ref(false)
const requiresApproval=ref(false)
const planning=ref(false)
let recorder:MediaRecorder|null=null
let audioChunks:Blob[]=[]
let hubConnection:HubConnection|null=null
const headers=()=>({'Content-Type':'application/json',...(token.value?{Authorization:`Bearer ${token.value}`}:{})})
async function bootstrapBrowserAuth():Promise<boolean>{
 try{
  const response=await fetch(`${api}/api/v1/browser-auth/antiforgery`,{credentials:'include'})
  if(!response.ok)return false
  const result=await response.json()
  csrfToken.value=String(result.requestToken||'')
  return !!csrfToken.value
 }catch{return false}
}
async function renewSession():Promise<boolean>{
 if(!csrfToken.value&&!await bootstrapBrowserAuth())return false
 if(!refreshInFlight){
  refreshInFlight=(async()=>{
   try{
    const response=await fetch(`${api}/api/v1/browser-auth/refresh`,{method:'POST',credentials:'include',headers:{'X-CSRF-TOKEN':csrfToken.value}})
    if(!response.ok)return false
    const result=await response.json()
    token.value=result.accessToken
    return !!token.value
   }catch{return false}
   finally{refreshInFlight=null}
  })()
 }
 return refreshInFlight
}
async function apiCall(path:string,init:RequestInit={},allowRefresh=true) {
 const request=()=>fetch(`${api}${path}`,{...init,headers:{...headers(),...(init.headers||{})}})
 let r=await request()
 if(r.status===401&&allowRefresh&&path!=='/api/v1/auth/refresh'&&await renewSession())r=await request()
 if(r.status===401){clearSession();throw new Error('登录已过期，请重新登录')}
 if(!r.ok){let m=`请求失败（${r.status}）`;try{m=(await r.json()).message||m}catch{};throw new Error(m)}
 return r.status===204?null:r.json()
}
async function auth(){
 busy.value=true;error.value=''
 try{
  if(!csrfToken.value&&!await bootstrapBrowserAuth())throw new Error('无法初始化安全认证，请确认 HTTPS 与 BrowserAuth:Origins 配置')
  const path=mode.value==='login'?'/api/v1/browser-auth/login':'/api/v1/browser-auth/register'
  const body=mode.value==='login'?{email:email.value,password:password.value}:{tenantName:tenantName.value,email:email.value,password:password.value,displayName:displayName.value}
  const r=await fetch(api+path,{method:'POST',credentials:'include',headers:{'Content-Type':'application/json','X-CSRF-TOKEN':csrfToken.value},body:JSON.stringify(body)})
  if(!r.ok){let m='认证失败';try{m=(await r.json()).message||m}catch{};throw new Error(m)}
  const result=await r.json();token.value=result.accessToken;await load()
 }catch(e){error.value=e instanceof Error?e.message:'认证失败'}finally{busy.value=false}
}
async function logout(){
 try{
  if(!csrfToken.value)await bootstrapBrowserAuth()
  await fetch(`${api}/api/v1/browser-auth/logout`,{method:'POST',credentials:'include',headers:{'X-CSRF-TOKEN':csrfToken.value,...(token.value?{Authorization:`Bearer ${token.value}`}:{})}})
 }catch{}
 clearSession()
}
function clearSession(){void stopHub();token.value='';csrfToken.value='';user.value=null;companies.value=[];systems.value=[];tasks.value=[];approvals.value=[];challenges.value=[];sessions.value=[];tenantUsers.value=[];auditEntries.value=[];active.value='overview'}
async function load(){user.value=await apiCall('/api/v1/me');await Promise.all([loadCompanies(),loadTasks(),loadSecurity()]);await connectHub()}
async function connectHub(){if(!token.value)return;await stopHub();const connection=new HubConnectionBuilder().withUrl(api+'/hubs/tasks',{accessTokenFactory:()=>token.value}).withAutomaticReconnect([0,2000,10000,30000]).build();connection.on('taskUpdated',()=>{void loadTasks()});connection.onreconnected(()=>{void loadTasks()});hubConnection=connection;try{await connection.start()}catch{hubConnection=null}}
async function stopHub(){if(hubConnection){const current=hubConnection;hubConnection=null;try{await current.stop()}catch{}}}
async function loadSecurity(){const [a,c,s]=await Promise.all([apiCall('/api/v1/approvals'),apiCall('/api/v1/auth-challenges'),apiCall('/api/v1/auth/sessions')]);approvals.value=a;challenges.value=c;sessions.value=s}
function currentSessionFamilyId(){try{const part=token.value.split('.')[1];if(!part)return '';const normalized=part.replace(/-/g,'+').replace(/_/g,'/');const padded=normalized.padEnd(Math.ceil(normalized.length/4)*4,'=');return JSON.parse(atob(padded)).sid||''}catch{return ''}}
async function revokeSession(familyId:string){try{await apiCall(`/api/v1/auth/sessions/${familyId}/revoke`,{method:'POST'});if(currentSessionFamilyId()===familyId){clearSession();return}sessions.value=sessions.value.map(s=>s.familyId===familyId?{...s,active:false,revokedAt:new Date().toISOString()}:s);await loadSecurity()}catch(e){error.value=e instanceof Error?e.message:'撤销登录会话失败'}}
async function loadAdmin(){if(!['Owner','Admin'].includes(user.value?.role||''))return;try{const params=new URLSearchParams({take:'100'});if(auditActionFilter.value.trim())params.set('action',auditActionFilter.value.trim());if(auditResourceFilter.value.trim())params.set('resourceType',auditResourceFilter.value.trim());if(auditFromUtc.value)params.set('fromUtc',new Date(auditFromUtc.value).toISOString());if(auditToUtc.value)params.set('toUtc',new Date(auditToUtc.value).toISOString());const [u,a]=await Promise.all([apiCall('/api/v1/users'),apiCall(`/api/v1/audit?${params.toString()}`)]);tenantUsers.value=u;auditEntries.value=a}catch(e){error.value=e instanceof Error?e.message:'加载管理数据失败'}}
async function createTenantUser(){try{await apiCall('/api/v1/users',{method:'POST',body:JSON.stringify({email:newUserEmail.value,displayName:newUserName.value,password:newUserPassword.value,role:newUserRole.value})});newUserEmail.value='';newUserName.value='';newUserPassword.value='';newUserRole.value='Operator';await loadAdmin()}catch(e){error.value=e instanceof Error?e.message:'创建用户失败'}}
async function updateTenantUserAccess(u:TenantUser){try{await apiCall(`/api/v1/users/${u.id}/access`,{method:'PUT',body:JSON.stringify({role:u.role,enabled:u.enabled})});await loadAdmin()}catch(e){error.value=e instanceof Error?e.message:'更新用户权限失败';await loadAdmin()}}
async function requestApproval(taskId:string){try{await apiCall(`/api/v1/tasks/${taskId}/approvals`,{method:'POST',body:JSON.stringify({reason:'需要人工审批后继续执行'})});await Promise.all([loadTasks(),loadSecurity()])}catch(e){error.value=e instanceof Error?e.message:'申请审批失败'}}
async function decideApproval(id:string,decision:'Approved'|'Rejected'){try{await apiCall(`/api/v1/approvals/${id}/decision`,{method:'POST',body:JSON.stringify({decision})});await Promise.all([loadTasks(),loadSecurity()])}catch(e){error.value=e instanceof Error?e.message:'审批操作失败'}}
async function resolveChallenge(id:string){try{await apiCall(`/api/v1/auth-challenges/${id}/resolve`,{method:'POST',body:JSON.stringify({userConfirmed:true})});await Promise.all([loadTasks(),loadSecurity()])}catch(e){error.value=e instanceof Error?e.message:'确认人工认证失败'}}
async function cancelChallenge(id:string){try{await apiCall(`/api/v1/auth-challenges/${id}/cancel`,{method:'POST'});await Promise.all([loadTasks(),loadSecurity()])}catch(e){error.value=e instanceof Error?e.message:'取消认证挑战失败'}}
async function cancelTask(id:string){try{await apiCall(`/api/v1/tasks/${id}/cancel`,{method:'POST'});await loadTasks()}catch(e){error.value=e instanceof Error?e.message:'取消任务失败'}}
async function retryTask(id:string){try{await apiCall(`/api/v1/tasks/${id}/retry`,{method:'POST'});await loadTasks()}catch(e){error.value=e instanceof Error?e.message:'重试任务失败'}}
async function loadCompanies(){companies.value=await apiCall('/api/v1/companies');if(!companies.value.some(x=>x.id===companyId.value))companyId.value=companies.value[0]?.id||'';await loadSystems()}
async function loadSystems(){if(!companyId.value){systems.value=[];systemId.value='';return}systems.value=await apiCall('/api/v1/systems?companyId='+encodeURIComponent(companyId.value));if(!systems.value.some(x=>x.id===systemId.value))systemId.value=systems.value[0]?.id||''}
async function createSystem(){try{await apiCall('/api/v1/systems',{method:'POST',body:JSON.stringify({companyId:companyId.value,name:systemName.value,adapterKey:adapterKey.value})});systemName.value='';await loadSystems()}catch(e){error.value=e instanceof Error?e.message:'创建系统失败'}}
async function loadTasks(){tasks.value=await apiCall('/api/v1/tasks');if(selectedTask.value)selectedTask.value=tasks.value.find(x=>x.id===selectedTask.value?.id)||selectedTask.value}
async function openTask(id:string){try{selectedTask.value=tasks.value.find(x=>x.id===id)||null;const [checkpoints,artifacts]=await Promise.all([apiCall(`/api/v1/tasks/${id}/checkpoints`),apiCall(`/api/v1/tasks/${id}/artifacts`)]);taskCheckpoints.value=checkpoints;taskArtifacts.value=artifacts}catch(e){error.value=e instanceof Error?e.message:'加载任务详情失败'}}
async function downloadArtifact(taskId:string,artifactId:string){try{const response=await fetch(`${api}/api/v1/tasks/${taskId}/artifacts/${artifactId}`,{headers:{Authorization:`Bearer ${token.value}`}});if(!response.ok)throw new Error('下载证据文件失败');const blob=await response.blob();const url=URL.createObjectURL(blob);const anchor=document.createElement('a');anchor.href=url;anchor.download=taskArtifacts.value.find(x=>x.id===artifactId)?.fileName||'artifact';anchor.click();URL.revokeObjectURL(url)}catch(e){error.value=e instanceof Error?e.message:'下载证据文件失败'}}
async function createCompany(){try{await apiCall('/api/v1/companies',{method:'POST',body:JSON.stringify({name:companyName.value})});companyName.value='';await loadCompanies()}catch(e){error.value=e instanceof Error?e.message:'创建失败'}}
async function generatePlan(){
 if(!instruction.value.trim()||!companyId.value)return
 planning.value=true;error.value=''
 try{
  const result=await apiCall('/api/v1/agent/plan',{method:'POST',body:JSON.stringify({companyId:companyId.value,systemId:systemId.value||null,instruction:instruction.value})})
  const planText=String(result.plan||"").trim().replace(/^```(?:json)?\s*/i,"").replace(/\s*```$/,"")
  instruction.value=planText
  try{
   const plan=JSON.parse(planText)
   requiresApproval.value=!!plan.requiresHumanApproval||!!plan.actions?.some((x:any)=>x.risk==='high'||x.action==='submit')
  }catch{requiresApproval.value=true;error.value='模型返回的计划不是有效 JSON，已默认要求审批，请检查计划内容'}
 }catch(e){error.value=e instanceof Error?e.message:'AI 计划生成失败'}finally{planning.value=false}
}
async function dispatch(){try{await apiCall('/api/v1/tasks',{method:'POST',body:JSON.stringify({companyId:companyId.value,systemId:systemId.value||null,instruction:instruction.value,inputMode:'Text',requiresApproval:requiresApproval.value})});instruction.value='';requiresApproval.value=false;await loadTasks()}catch(e){error.value=e instanceof Error?e.message:'派发失败'}}
async function toggleRecording(){
 if(recording.value&&recorder){recorder.stop();recording.value=false;return}
 error.value=''
 try{
  if(!navigator.mediaDevices?.getUserMedia||typeof MediaRecorder==='undefined')throw new Error('当前浏览器不支持麦克风录音')
  if(!MediaRecorder.isTypeSupported('audio/webm'))throw new Error('当前浏览器不支持 WebM 音频录制')
  const stream=await navigator.mediaDevices.getUserMedia({audio:true})
  audioChunks=[]
  recorder=new MediaRecorder(stream,{mimeType:'audio/webm'})
  recorder.ondataavailable=e=>{if(e.data.size)audioChunks.push(e.data)}
  recorder.onstop=async()=>{
   stream.getTracks().forEach(track=>track.stop())
   const blob=new Blob(audioChunks,{type:'audio/webm'})
   if(!blob.size)return
   try{
    const response=await fetch(api+'/api/v1/voice/transcriptions',{method:'POST',headers:{Authorization:'Bearer '+token.value,'Content-Type':'audio/webm'},body:blob})
    if(!response.ok){let message='语音识别失败';try{const body=await response.json();message=body.detail||body.message||message}catch{};throw new Error(message)}
    const result=await response.json()
    if(result.text)instruction.value=result.text
    else throw new Error('没有识别到语音内容')
   }catch(e){error.value=e instanceof Error?e.message:'语音识别失败'}
  }
  recorder.start()
  recording.value=true
 }catch(e){error.value=e instanceof Error?e.message:'无法启动麦克风'}
}
async function speakInstruction(){
 if(!instruction.value.trim())return
 try{
  const response=await fetch(api+'/api/v1/voice/speech',{method:'POST',headers:headers(),body:JSON.stringify({text:instruction.value})})
  if(!response.ok)throw new Error('语音合成失败或尚未配置语音服务')
  const url=URL.createObjectURL(await response.blob())
  const audio=new Audio(url)
  audio.onended=()=>URL.revokeObjectURL(url)
  audio.onerror=()=>URL.revokeObjectURL(url)
  await audio.play()
 }catch(e){error.value=e instanceof Error?e.message:'语音合成失败'}
}

onMounted(async()=>{
 if(await bootstrapBrowserAuth()&&await renewSession()){
  try{await load()}catch{await logout()}
 }
})
onUnmounted(()=>{if(recorder?.state==='recording')recorder.stop();void stopHub()})
</script>
<template>
<div v-if="!ready" class="auth-shell"><form class="auth-card" @submit.prevent="auth">
 <div class="brand-icon auth-logo"><Bot :size="25"/></div><span class="eyebrow">MYAIRPA · ENTERPRISE AUTOMATION</span>
 <h1>{{mode==='login'?'登录工作空间':'创建首个工作空间'}}</h1><p class="auth-subtitle">{{mode==='login'?'使用企业账号继续':'首次注册创建租户和 Owner 管理员'}}</p>
 <label v-if="mode==='register'">租户名称<input v-model="tenantName" required placeholder="企业/组织名称"/></label>
 <label v-if="mode==='register'">显示名称<input v-model="displayName" placeholder="管理员姓名"/></label>
 <label>邮箱<input v-model="email" type="email" required autocomplete="username"/></label>
 <label>密码<input v-model="password" type="password" required minlength="12" autocomplete="current-password" placeholder="至少 12 位"/></label>
 <p v-if="error" class="error-text">{{error}}</p><button class="primary auth-submit" :disabled="busy">{{busy?'请稍候…':mode==='login'?'登录':'创建工作空间'}}</button>
 <button type="button" class="auth-switch" @click="mode=mode==='login'?'register':'login';error=''">{{mode==='login'?'首次使用？创建工作空间':'已有账号？返回登录'}}</button>
 <small>请勿在此输入 UKey PIN、验证码或第三方系统密码。</small>
</form></div>
<div v-else class="shell">
 <aside class="sidebar"><div class="brand"><div class="brand-icon"><Bot :size="22"/></div><div><b>MyAIRPA</b><small>智能流程自动化</small></div></div>
 <div class="workspace"><span class="dot"></span>工作空间 <span class="muted">{{user?.role}}</span></div><div class="nav-label">工作台</div>
 <button :class="{selected:active==='overview'}" @click="active='overview'"><Activity/>总览</button>
 <button :class="{selected:active==='tasks'}" @click="active='tasks'"><ClipboardList/>任务中心</button>
 <button :class="{selected:active==='companies'}" @click="active='companies'"><Building2/>企业与系统</button>
 <button :class="{selected:active==='security'}" @click="active='security';loadSecurity()"><ShieldCheck/>审批与认证</button>
 <button v-if="['Owner','Admin'].includes(user?.role||'')" :class="{selected:active==='admin'}" @click="active='admin';loadAdmin()"><ShieldCheck/>审计与用户管理</button>
 <div class="sidebar-bottom">AI 驱动 · 人机协同 · 全程可审计</div></aside>
 <main class="main"><header><div><span class="eyebrow">AUTOMATION COMMAND CENTER</span><h1>智能自动化工作台</h1><p>{{user?.email}} · {{user?.role}}</p></div><button class="logout-button" @click="logout"><LogOut :size="16"/>退出</button></header>
 <p v-if="error" class="error-banner">{{error}}</p><section class="hero"><div><span class="pill"><span class="dot"></span>已通过身份认证</span><h2>你好，今天有什么任务？</h2><p>描述你想完成的工作，AI 将规划步骤并调用已授权的自动化能力。</p></div><div class="hero-art"><div class="orb orb1"></div><div class="orb orb2"></div><Bot :size="76"/></div></section>
 <section class="dispatch card"><div class="section-heading"><div><span class="eyebrow">NEW AUTOMATION</span><h3>派发新任务</h3></div><span class="hint">租户范围由服务端身份验证决定</span></div>
 <div class="scope"><label>目标企业<select v-model="companyId" @change="loadSystems"><option value="" disabled>请选择企业</option><option v-for="c in companies" :key="c.id" :value="c.id">{{c.name}}</option></select></label></div>
 <textarea v-model="instruction" placeholder="例如：登录 A 系统，查询本月社保缴纳记录并下载报表……"></textarea>
 <div class="composer-foot"><label class="hint"><input type="checkbox" v-model="requiresApproval"/>执行前需要审批</label><button class="text-button" :disabled="!companyId||!instruction.trim()||planning" @click="generatePlan"><Sparkles :size="16"/>{{planning?'生成中…':'AI 规划'}}</button><button class="text-button" :disabled="!companyId" @click="toggleRecording"><Mic :size="16"/>{{recording?'停止录音':'语音输入'}}</button><button class="text-button" :disabled="!instruction.trim()" @click="speakInstruction"><Volume2 :size="16"/>朗读</button><button class="primary" :disabled="!instruction.trim()||!companyId" @click="dispatch"><Plus :size="17"/>派发任务</button></div></section>
 <section class="stats"><div class="stat card"><span>任务总数</span><b>{{tasks.length}}</b><small>最近 100 条</small></div><div class="stat card"><span>执行中</span><b>{{tasks.filter(t=>t.status==='Running').length}}</b><small>实时状态</small></div><div class="stat card"><span>已完成</span><b>{{tasks.filter(t=>t.status==='Succeeded').length}}</b><small>成功任务</small></div><div class="stat card"><span>企业数量</span><b>{{companies.length}}</b><small>当前租户范围</small></div></section>
 <section v-if="active==='admin'" class="card task-panel"><div class="section-heading"><h3>租户用户</h3><button class="text-button" @click="loadAdmin"><RefreshCw :size="15"/>刷新</button></div><div class="company-create"><input v-model="newUserEmail" type="email" placeholder="用户邮箱"/><input v-model="newUserName" placeholder="显示名称"/><input v-model="newUserPassword" type="password" placeholder="初始密码（至少 12 位）"/><select v-model="newUserRole"><option value="Admin">Admin</option><option value="Operator">Operator</option><option value="Viewer">Viewer</option></select><button class="primary" :disabled="!newUserEmail.trim()||newUserPassword.length<12" @click="createTenantUser"><Plus :size="16"/>创建用户</button></div><div v-for="u in tenantUsers" :key="u.id" class="task-row"><div class="task-info"><b>{{u.displayName}} · {{u.email}}</b><small>{{u.id}} · {{new Date(u.createdAt).toLocaleString()}}</small></div><div v-if="user?.role==='Owner'" class="task-actions"><select v-model="u.role"><option value="Admin">Admin</option><option value="Operator">Operator</option><option value="Viewer">Viewer</option></select><label class="hint"><input v-model="u.enabled" type="checkbox"/>启用</label><button class="text-button" @click="updateTenantUserAccess(u)">保存</button></div><span v-else class="status">{{u.role}} · {{u.enabled?'启用':'停用'}}</span></div><div class="section-heading"><h3>审计记录</h3></div><div class="company-create"><input v-model="auditActionFilter" placeholder="按 Action 精确筛选"/><input v-model="auditResourceFilter" placeholder="按 ResourceType 精确筛选"/><input v-model="auditFromUtc" type="datetime-local" aria-label="开始时间"/><input v-model="auditToUtc" type="datetime-local" aria-label="结束时间"/><button class="text-button" @click="loadAdmin">筛选</button><button class="text-button" @click="auditActionFilter='';auditResourceFilter='';auditFromUtc='';auditToUtc='';loadAdmin()">清除</button></div><div v-for="a in auditEntries" :key="a.id" class="task-row"><div class="task-info"><b>{{a.action}} · {{a.resourceType}}</b><small>{{a.resourceId}} · {{a.ipAddress||'IP 未记录'}} · {{new Date(a.createdAt).toLocaleString()}}</small></div></div><p v-if="!auditEntries.length" class="hint">暂无审计记录。</p></section>
 <section v-if="active==='security'" class="card task-panel"><div class="section-heading"><h3>待处理审批</h3><button class="text-button" @click="loadSecurity"><RefreshCw :size="15"/>刷新</button></div>
 <div v-for="a in approvals.filter(x=>x.status==='Pending')" :key="a.id" class="task-row"><div class="task-info"><b>{{a.reason}}</b><small>任务 {{a.taskId}} · {{new Date(a.createdAt).toLocaleString()}}</small></div><span class="status">{{a.status}}</span><div v-if="['Owner','Admin'].includes(user?.role||'')" class="task-actions"><button class="text-button" @click="decideApproval(a.id,'Approved')">批准</button><button class="text-button" @click="decideApproval(a.id,'Rejected')">拒绝</button></div></div>
 <p v-if="!approvals.some(x=>x.status==='Pending')" class="hint">当前没有待处理审批。</p>
 <div class="section-heading"><h3>认证人工接管</h3></div><div v-for="h in challenges" :key="h.id" class="task-row"><div class="task-info"><b>{{h.displayMessage}}</b><small>{{h.type}} · {{h.id}} · 截止 {{new Date(h.expiresAt).toLocaleString()}}</small></div><span class="status">{{h.status}}</span><div v-if="h.status==='WaitingForUser'&&['Owner','Admin','Operator'].includes(user?.role||'')" class="task-actions"><button class="text-button" @click="resolveChallenge(h.id)">已在外部完成登录</button><button class="text-button" @click="cancelChallenge(h.id)">取消接管</button></div></div><p v-if="!challenges.length" class="hint">暂无认证挑战。验证码、PIN 和密码不会在此展示。</p><div class="section-heading"><h3>登录设备与会话</h3><button class="text-button" @click="loadSecurity"><RefreshCw :size="15"/>刷新</button></div><div v-for="s in sessions" :key="s.familyId" class="task-row"><div class="task-info"><b>{{s.active?'有效会话':'已失效会话'}}</b><small>创建 {{new Date(s.createdAt).toLocaleString()}} · 最近刷新 {{new Date(s.lastRotatedAt).toLocaleString()}} · IP {{s.lastIpAddress||'未知'}}</small></div><span class="status">{{s.active?'有效':'已撤销/过期'}}</span><button v-if="s.active" class="text-button" @click="revokeSession(s.familyId)">撤销此会话</button></div><p v-if="!sessions.length" class="hint">暂无登录会话记录。</p><small class="hint">撤销会话会立即禁用该会话的 Refresh Token 和携带 sid 的 Access Token；部署前签发、未携带 sid 的旧 Access Token 可能在过期前仍有效。</small></section>
 <section v-else-if="active==='companies'" class="card task-panel"><div class="section-heading"><h3>企业管理</h3></div><div class="company-create"><input v-model="companyName" placeholder="新企业名称"/><button class="primary" :disabled="!companyName.trim()||!['Owner','Admin'].includes(user?.role||'')" @click="createCompany"><Plus :size="16"/>添加企业</button></div><div v-for="c in companies" :key="c.id" class="task-row"><Building2/><b>{{c.name}}</b></div>
 <div class="section-heading"><h3>系统适配器</h3></div><div class="company-create"><select v-model="companyId" @change="loadSystems"><option v-for="c in companies" :key="c.id" :value="c.id">{{c.name}}</option></select><input v-model="systemName" placeholder="系统名称"/><input v-model="adapterKey" placeholder="适配器 Key（如 dry-run）"/><button class="primary" :disabled="!companyId||!systemName.trim()||!['Owner','Admin'].includes(user?.role||'')" @click="createSystem"><Plus :size="16"/>添加系统</button></div>
 <div v-for="s in systems" :key="s.id" class="task-row"><Workflow/><div class="task-info"><b>{{s.name}}</b><small>{{s.adapterKey}} · {{s.id}}</small></div><span class="status">{{s.enabled?'启用':'停用'}}</span></div></section>
 <section v-else class="card task-panel"><div class="section-heading"><h3>最近任务</h3><button class="text-button" @click="loadTasks"><RefreshCw :size="15"/>刷新</button></div>
 <div v-if="tasks.length" class="task-list"><div v-for="t in tasks" :key="t.id" class="task-row"><div class="task-icon"><Workflow/></div><div class="task-info"><b>{{t.instruction}}</b><small>{{t.traceId}} · {{new Date(t.createdAt).toLocaleString()}}</small></div><span class="status">{{t.status}}</span><div class="task-actions"><button class="text-button" @click="openTask(t.id)">查看详情</button><button v-if="t.status==='Failed'" class="text-button" @click="retryTask(t.id)">重试</button><button v-if="['Queued','WaitingForConfiguration','AwaitingApproval','WaitingForHuman'].includes(t.status)" class="text-button" @click="cancelTask(t.id)">取消</button><button v-if="t.status==='Queued'&&user?.role!=='Viewer'" class="text-button" @click="requestApproval(t.id)">申请审批</button></div></div></div>
 <div v-else class="empty"><div class="empty-icon"><ClipboardList :size="25"/></div><b>还没有自动化任务</b><span>派发第一个任务，开始构建自动化工作流。</span></div></section>
 <section v-if="selectedTask" class="card task-panel"><div class="section-heading"><div><span class="eyebrow">TASK DETAIL</span><h3>任务执行详情</h3></div><button class="text-button" @click="selectedTask=null">关闭</button></div><div class="task-row"><div class="task-info"><b>{{selectedTask.instruction}}</b><small>{{selectedTask.traceId}} · {{selectedTask.id}}</small></div><span class="status">{{selectedTask.status}}</span></div><p v-if="selectedTask.lastError" class="error-text">{{selectedTask.lastError}}</p><p class="hint">执行尝试：{{selectedTask.attemptCount??0}} / {{selectedTask.maxAttempts??0}}</p><div class="section-heading"><h3>执行检查点</h3></div><div v-for="p in taskCheckpoints" :key="p.sequence" class="task-row"><div class="task-info"><b>{{p.sequence}}. {{p.stage}} · {{p.status}}</b><small>{{new Date(p.createdAt).toLocaleString()}} · SHA-256 {{p.payloadSha256||'无'}}</small></div></div><p v-if="!taskCheckpoints.length" class="hint">暂无执行检查点。</p><div class="section-heading"><h3>执行证据</h3></div><div v-for="a in taskArtifacts" :key="a.id" class="task-row"><div class="task-info"><b>{{a.fileName}}</b><small>{{a.contentType}} · {{a.sizeBytes}} bytes · SHA-256 {{a.sha256}}</small></div><button class="text-button" @click="downloadArtifact(selectedTask.id,a.id)">下载</button></div><p v-if="!taskArtifacts.length" class="hint">暂无任务证据文件。</p><div v-if="selectedTask.resultJson" class="section-heading"><h3>执行结果</h3></div><pre v-if="selectedTask.resultJson" class="task-result">{{selectedTask.resultJson}}</pre></section>
 <footer>MyAIRPASystem · Enterprise AI + RPA Platform <span>安全、可控、可追溯</span></footer></main></div>
</template>
