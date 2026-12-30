import assert from 'node:assert/strict'
import {report} from '../source/dashboard/engine.mjs'
const now=Date.parse('2026-12-30T04:00:00Z')
const rows=['2026-12-23T15:59:59Z','2026-12-23T16:00:00Z','2026-12-29T04:00:00Z','2026-12-29T16:00:00Z','2026-12-30T04:00:00Z'].map((s,i)=>({at:Date.parse(s),name:i%2?'a':'b',u:[80,20,10,4,90,null]}))
const run=(mode,start,end)=>report(rows,{zone:'Asia/Singapore',now,mode,start,end})
assert.deepEqual(run('last24h').total,[160,40,20,8,180,null])
assert.equal(run('last7d').total[4],270)
assert.equal(run('date','2026-12-30','2026-12-30').total[4],180)
assert.equal(run('range','2026-12-29','2026-12-30').models.get('b')[4],180)
console.log('Dashboard window tests passed')
