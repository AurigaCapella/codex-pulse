import {add,dayFor,keys,report,shift} from './engine.mjs'
const $=id=>document.getElementById(id)
const paths={
 help:'M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20 M9 9a3 3 0 1 1 4.7 2.5Q12 12.5 12 14 M12 17h.01',
 download:'M12 3v12m-5-5 5 5 5-5M4 15v4q0 2 2 2h12q2 0 2-2v-4',
 folder:'M3 6q0-2 2-2h5l2 3h7q2 0 2 2v9q0 2-2 2H5q-2 0-2-2zM9 13h6m-3-3v6',
 globe:'M12 22a10 10 0 1 0 0-20 10 10 0 0 0 0 20 M2 12h20M12 2q-9 10 0 20 9-10 0-20',
 chevron:'m6 9 6 6 6-6',close:'m5 5 14 14M5 19 19 5',
 shield:'M12 2 3.5 5v6q0 7 8.5 11 8.5-4 8.5-11V5zM8 12l3 3 5-6',
 layers:'m12 3 10 5-10 5L2 8zM2 12l10 5 10-5M2 16l10 5 10-5',
 input:'M13 5H5v14h8M10 12h12m-7-5-5 5 5 5',
 output:'M12 5H4v14h8M10 12h12m-5-5 5 5-5 5',
 cache:'M4 6a8 3 0 1 0 16 0 8 3 0 1 0-16 0v12a8 3 0 0 0 16 0V6M4 12a8 3 0 0 0 16 0'
}
function icon(name){return `<svg aria-hidden="true" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="1.8" stroke-linecap="round" stroke-linejoin="round"><path d="${paths[name]}"/></svg>`}
document.querySelectorAll('[data-icon]').forEach(el=>el.innerHTML=icon(el.dataset.icon))
const esc=s=>String(s).replaceAll('&','&amp;').replaceAll('<','&lt;').replaceAll('>','&gt;').replaceAll('"','&quot;')
const fmt=n=>n==null?'—':n.toLocaleString('en-US')
const compact=n=>{
 if(n==null)return '—'
 const unit=Math.min(5,Math.max(0,Math.floor(Math.log10(n||1)/3)))
 return unit?Number((n/1000**unit).toFixed(2))+['','K','M','B','T','P'][unit]:fmt(n)
}
const colors=['#5358e9','#16b8a6','#ffa94f','#a17af5','#4786da','#df6b85','#549765']
const color=i=>colors[i%colors.length]
const local=Intl.DateTimeFormat().resolvedOptions().timeZone||'UTC'
const clock=()=>Date.now()
let state={mode:'last7d',zone:local,start:'',end:'',now:clock()}
let data={charges:[],d:{files:0}},group='models',r,models,series
const regions=[['Asia/Shanghai','上海 UTC+8'],['Asia/Singapore','新加坡 UTC+8'],['Asia/Tokyo','东京 UTC+9'],['UTC','UTC'],['Europe/London','伦敦'],['America/New_York','纽约'],['America/Los_Angeles','洛杉矶']]
$('zone').add(new Option('本地 · '+local.replaceAll('_',' '),local))
for(const [id,name] of regions)if(id!==local)$('zone').add(new Option(name,id))
$('zone').onchange=()=>{state.zone=$('zone').value;render()}
const dayMs=86400000
function getSeries(charges){
 if(state.mode==='last24h'||r.start===r.end){
  const roll=state.mode==='last24h',begin=state.now-dayMs
  const time=new Intl.DateTimeFormat('en-GB',{timeZone:state.zone,hour:'2-digit',minute:'2-digit',hourCycle:'h23'})
  const day=dayFor(state.zone)
  const slots=Array.from({length:24},(_,i)=>[roll?time.format(begin+i*36e5):String(i).padStart(2,'0')+':00',Array(6).fill(0)])
  for(const {at,u} of charges){
   if(roll?at<begin||at>=state.now:day(at)!==r.start)continue
   const idx=roll?Math.floor((at-begin)/36e5):Number(time.format(at).slice(0,2))
   slots[idx][1]=add(slots[idx][1],u)
  }
  return slots
 }
 const span=Math.round((Date.parse(r.end)-Date.parse(r.start))/dayMs)+1
 if(span>366)return [...r.days].sort(([a],[b])=>a.localeCompare(b))
 return Array.from({length:span},(_,i)=>{const date=shift(r.start,i);return [date,r.days.get(date)||Array(6).fill(0)]})
}
function curve(points){
 let d='M'+points[0].join(' ')
 for(let i=1;i<points.length;i++){
  const [x,y]=points[i-1],[xx,yy]=points[i],gap=(xx-x)*.4
  d+=`C${x+gap} ${y} ${xx-gap} ${yy} ${xx} ${yy}`
 }
 return d
}
function spark(vals,i){
 if(vals.length<2||vals.some(v=>v==null)||!Math.max(...vals))return ''
 const min=Math.min(...vals),max=Math.max(...vals)
 const pts=vals.map((v,j)=>[j*96/(vals.length-1)+2,30-25*(v-min)/(max-min||1)])
 const d=curve(pts)
 return `<svg viewBox="0 0 100 40" preserveAspectRatio="none" aria-hidden="true"><defs><linearGradient id="s${i}" x2="0" y2="1"><stop stop-color="currentColor" stop-opacity=".19"/><stop offset="1" stop-color="currentColor" stop-opacity="0"/></linearGradient></defs><path d="${d}V39H2Z" fill="url(#s${i})"/><path d="${d}" fill="none" stroke="currentColor" stroke-width="2.2" stroke-linecap="round"/></svg>`
}
function metrics(){
 const defs=[['总 Token','layers',4,colors[0]],['输入 Token','input',0,'#3286ee'],['输出 Token','output',2,'#0caf92'],['缓存命中率','cache',-1,'#ed9327']]
 $('metrics').innerHTML=defs.map(([name,ic,k,tone],i)=>{
  const value=u=>k===-1?(u[0]&&u[1]!=null?100*u[1]/u[0]:null):u[k]
  const n=value(r.total),v=k===-1&&n!=null?n.toFixed(1)+'%':compact(n)
  return `<article class="metric" style="--tone:${tone};--soft:${tone}17"><div class="metrichead"><i>${icon(ic)}</i>${name}</div><div class="reading"><b title="${k===-1?v:fmt(n)}">${v}</b>${spark(series.map(p=>value(p[1])),i)}</div></article>`
 }).join('')
}
function plot(){
 const el=$('chart'),w=el.clientWidth,h=el.clientHeight
 if(!r||!w)return
 el.onpointermove=el.onpointerleave=null
 const k=Number($('metric').value)
 if(!models.length||!series.length||r.total[k]==null){
  el.innerHTML=`<div class="empty">${!models.length?'所选时段没有记录':'日志未完整记录该指标'}</div>`;return
 }
 const vals=series.map(s=>s[1][k])
 const top=Math.max(...vals,4),power=10**Math.floor(Math.log10(top/4))
 const step=([1,1.25,1.5,2,2.5,3,4,5,6,7,8,9,10].find(n=>power*n*4>=top)||10)*power
 const y=h-34,x=49,end=w-19
 const pts=vals.map((v,i)=>[x+(end-x)*i/Math.max(1,vals.length-1),y-(y-15)*v/(step*4)])
 const path=curve(pts),tickCount=Math.min(vals.length,w<435?4:7)
 const ticks=new Set(Array.from({length:tickCount},(_,i)=>Math.round(i*(vals.length-1)/Math.max(1,tickCount-1))))
 let html=`<svg viewBox="0 0 ${w} ${h}" role="img" aria-label="${$('metric').selectedOptions[0].textContent}趋势"><defs><linearGradient id="area" x2="0" y2="1"><stop stop-color="#6269fa" stop-opacity=".25"/><stop offset="1" stop-color="#737bff" stop-opacity=".015"/></linearGradient></defs>`
 for(let i=0;i<5;i++){
  const yy=y-(y-15)*i/4
  html+=`<path d="M${x} ${yy}H${end}" stroke="#e6eaf2" stroke-dasharray="${i?'4 4':'0'}"/><text x="${x-10}" y="${yy+4}" text-anchor="end">${compact(step*i)}</text>`
 }
 html+=`<path d="${path}V${y}H${x}Z" fill="url(#area)"/><path d="${path}" fill="none" stroke="#555bee" stroke-width="3" stroke-linejoin="round" stroke-linecap="round"/>`
 pts.forEach(([xx,yy],i)=>{
  if(pts.length<=14)html+=`<circle cx="${xx}" cy="${yy}" r="4.3" fill="white" stroke="#555bee" stroke-width="2.5"/>`
  const label=series[i][0]
  if(ticks.has(i))html+=`<text x="${xx}" y="${y+24}" text-anchor="middle">${label.includes(':')?label:label.slice(5).replace('-','/')}</text>`
 })
 el.innerHTML=html+`<g id="pointer" opacity="0"><path d="M0 10V${y}" stroke="#8991ed" stroke-dasharray="4 3"/><circle id="point" r="6" stroke="white" stroke-width="2" fill="#555bee"/></g></svg><div id="tip" class="tip" hidden></div>`
 el.onpointermove=e=>{
  const idx=Math.min(vals.length-1,Math.max(0,Math.round((e.clientX-el.getBoundingClientRect().left-x)/(end-x)*(vals.length-1))))
  const [xx,yy]=pts[idx],tip=$('tip')
  $('pointer').setAttribute('opacity','1');$('pointer').setAttribute('transform','translate('+xx+' 0)');$('point').setAttribute('cy',yy)
  tip.hidden=false;tip.style.left=Math.min(w-70,Math.max(70,xx))+'px'
  tip.style.top=(yy<100?yy+15:yy-74)+'px'
  tip.innerHTML=series[idx][0]+'<br><b>'+fmt(vals[idx])+'</b>'
 }
 el.onpointerleave=()=>{$('pointer').setAttribute('opacity',0);$('tip').hidden=true}
}
$('metric').onchange=plot
new ResizeObserver(plot).observe($('chart'))
function share(){
 if(!models.length||!r.total[4]){$('share').innerHTML='<div class="empty">暂无模型占比</div>';return}
 let offset=0,arcs='',legend=''
 models.forEach(([label,u],i)=>{
  const size=u[4]*100/r.total[4],gap=models.length===1?0:Math.min(.65,size*.13)
  arcs+=`<circle cx="90" cy="90" r="73" pathLength="100" stroke="${color(i)}" stroke-dasharray="${size-gap} ${100-size+gap}" stroke-dashoffset="${-offset}" />`
  offset+=size
  legend+=`<div class="legendrow"><i class="dot" style="background:${color(i)}"></i><span title="${esc(label)}">${esc(label)}</span><b>${size.toFixed(1)}%</b></div>`
 })
 $('share').innerHTML=`<div class="ring"><svg viewBox="0 0 180 180"><g fill="none" stroke-width="25" transform="rotate(-90 90 90)">${arcs}</g></svg><div><b>${models.length}</b>个模型</div></div><div class="legend">${legend}</div>`
}
function mark(id,key,value){
 for(const el of $(id).children)el.setAttribute('aria-pressed',String(el.dataset[key]===value))
}
function table(){
 mark('tabs','group',group)
 const byModel=group==='models',rows=byModel?models:[...r.days].sort(([a],[b])=>b.localeCompare(a))
 $('category').textContent=byModel?'模型':'日期'
 const cells=u=>[0,1,5,2,3,4].map(i=>'<td>'+fmt(u[i])+'</td>').join('')
 $('body').innerHTML=rows.map(([name,u],i)=>`<tr><td>${byModel?'<i class="dot" style="background:'+color(i)+'"></i>':''}${esc(name)}</td>${cells(u)}</tr>`).join('')
 $('foot').innerHTML='<tr><td>合计</td>'+cells(r.total)+'</tr>'
 $('note').hidden=!rows.length||!r.total.includes(null)
 $('note').textContent='— 表示日志中的该字段不完整，或合计超过安全整数范围。'
}
$('tabs').onclick=e=>{if(e.target.dataset.group){group=e.target.dataset.group;table()}}
function render(){
 state.now=clock()
 const charges=data.charges
 r=report(charges,state)
 models=[...r.models].sort((a,b)=>b[1][4]-a[1][4])
 series=getSeries(charges)
 mark('presets','mode',state.mode)
 const d=data?.d
 $('badge').textContent=d.errors+d.partial+d.baselines+d.resets?'查看提示':'本地监测'
 $('badge').classList.toggle('real',!d.errors&&!d.partial&&!d.baselines&&!d.resets)
 $('description').textContent=!data.updated?'正在扫描本地日志…':!d.files?'未找到日志，请检查 CODEX_HOME 或用户目录下的 .codex':'已读取 '+d.files+' 个文件 · '+new Date(data.updated).toLocaleTimeString()+' 更新 · '+(state.mode==='last24h'?'过去 24 小时':r.start+' 至 '+r.end)
 metrics();plot();share();table()
}
$('export').onclick=()=>{
 const asObject=u=>Object.fromEntries(keys.map((k,i)=>[k,u[i]]))
 const summary={source:'local',mode:state.mode,timezone:state.zone,as_of:new Date(state.now).toISOString(),start:state.mode==='last24h'?new Date(state.now-dayMs).toISOString():r.start,end:state.mode==='last24h'?new Date(state.now).toISOString():r.end,daily:r.daily,models:models.map(([model,u])=>({model,...asObject(u)})),total:asObject(r.total),diagnostics:data?.d}
 const url=URL.createObjectURL(new Blob([JSON.stringify(summary,null,2)],{type:'application/json'}))
 const a=document.createElement('a');a.href=url;a.download=`taffrail-${r.start}-${r.end}.json`;a.click();setTimeout(()=>URL.revokeObjectURL(url),3000)
}
const modal=$('modal')
function dialog(title,html){
 $('dialogTitle').textContent=title;$('popup').innerHTML=html
 if(!modal.open)modal.showModal()
}
$('close').onclick=()=>modal.close()
modal.onclick=e=>{if(e.target===modal){const b=modal.getBoundingClientRect();if(e.clientX<b.left||e.clientX>b.right||e.clientY<b.top||e.clientY>b.bottom)modal.close()}}
modal.onclose=()=>{}
$('presets').onclick=e=>{
 const mode=e.target.dataset.mode
 if(!mode)return
 if(mode.startsWith('last')){state.mode=mode;render();return}
 const range=mode==='range',today=dayFor(state.zone)(clock())
 dialog(range?'自定义区间':'指定日期',`<div class="dialogrow"><label>${range?'开始日期':'日期'}<input id="start" type="date" required min="0001-01-01" max="9999-12-31" value="${range?r.start:today}"></label>${range?'<label>结束日期<input type="date" id="end" required min="0001-01-01" max="9999-12-31" value="'+r.end+'"></label>':''}</div><p class="hint">按所选时区的自然日统计${range?'，包含首尾两天':''}。</p><button class="primary" id="apply">应用</button>`)
 $('apply').onclick=()=>{
  const a=$('start'),b=range?$('end'):a
  b.setCustomValidity(a.value>b.value?'结束日期不能早于开始日期':'')
  if(!a.reportValidity()||!b.reportValidity())return
  state={...state,mode,start:a.value,end:b.value};modal.close();render()
 }
}
$('about').onclick=()=>dialog('本地自动监测','<p>按 CODEX_HOME 或用户目录下的 .codex 自动读取 sessions 和 archived_sessions。每 30 秒扫描，点击立即刷新可提前检查。</p><p>最近七天包含今天和之前六天。缓存读取已包含在输入中，推理不重复计入总量。统计不代表订阅额度。</p><p>退出 Codex Taffrail 即可停止监测。网页只在这台电脑上访问。</p>')
$('downloads').onclick=$('badge').onclick=()=>{
 const d=data.d
 dialog('本地扫描结果',`<p>读取 ${d.files} 个文件，去重 ${d.duplicates} 条记录。</p><p>读取或解析异常 ${d.errors} 条，未写完的尾行 ${d.partial} 条，计数重置 ${d.resets} 次，无法完整归属的基线或间隔 ${d.baselines} 处。</p><p class="hint">诊断覆盖全部本地日志。遇到异常或缺少历史记录时，结果可能不完整。</p>`)
}
let busy=false,timer,requested=0
document.addEventListener('visibilitychange',()=>{if(document.hidden)clearTimeout(timer);else update()})
async function update(force=false){
 if(busy)return
 busy=true
 clearTimeout(timer)
 try{
  if(!force&&document.hidden)return
  if(!force&&data.updated){
   const version=await (await fetch('version',{cache:'no-store'})).json()
   if(version===data.updated)return
  }
  if(force)requested=Date.now()
  const response=await fetch(force?'refresh':'stats',{cache:'no-store'})
  const result=await response.json()
  if(result.failed)throw Error()
  if(!result.waiting)data=result
  if(result.updated>=requested)requested=0
  $('choose').textContent=requested?'扫描中…':'立即刷新'
  if(requested) $('description').textContent='正在重新扫描本地日志…'
  else if(data.updated)render()
 }catch{
  requested=0
  $('description').textContent='无法更新，当前显示上次结果。请检查Codex Taffrail是否仍在运行'
  $('choose').textContent='重试'
 }finally{
  busy=false
  if(!document.hidden)timer=setTimeout(update,requested||!data.updated?1200:5000)
 }
}
$('choose').onclick=()=>update(true)
render()
update()
