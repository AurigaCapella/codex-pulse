// The native process has already reconciled the events.
export const keys=['input_tokens','cached_input_tokens','output_tokens','reasoning_output_tokens','total_tokens','cache_write_input_tokens']
const zero=()=>[0,0,0,0,0,0]
export function add(a,b){
 return a.map((x,i)=>x===null||b[i]===null||!Number.isSafeInteger(x+b[i])?null:x+b[i])
}
export const shift=(day,n)=>new Date(Date.parse(day+'T00:00:00Z')+86400000*n).toISOString().slice(0,10)
export function dayFor(zone){
 const fmt=new Intl.DateTimeFormat('sv-SE',{timeZone:zone,year:'numeric',month:'2-digit',day:'2-digit'})
 return t=>fmt.format(t)
}
export function report(charges,{mode,zone,start,end,now}){
 const day=dayFor(zone),today=day(now),lower=now-86400000
 if(mode==='last7d'){start=shift(today,-6);end=today}
 if(mode==='last24h'){start=day(lower);end=today}
 const days=new Map(),models=new Map(),groups=new Map()
 let total=zero()
 const group=(map,k,u)=>map.set(k,add(map.get(k)||zero(),u))
 for(const {at,name,u} of charges){
  if((mode==='last24h'||mode==='last7d')&&at>=now||mode==='last24h'&&at<lower)continue
  const date=day(at)
  if(date<start||date>end)continue
  group(models,name,u);group(days,date,u);total=add(total,u)
  if(!groups.has(date))groups.set(date,new Map())
  group(groups.get(date),name,u)
 }
 const daily=[]
 for(const [date,byModel] of groups)for(const [model,u] of byModel)daily.push({date,model,...Object.fromEntries(keys.map((k,i)=>[k,u[i]]))})
 return {start,end,total,days,models,daily}
}
