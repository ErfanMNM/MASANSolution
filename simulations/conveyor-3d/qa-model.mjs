import assert from 'node:assert/strict';
import { writeFileSync } from 'node:fs';
import { ConveyorModel } from './model.mjs';
const results = [];
function invariant(model) {
  const s = model.snapshot();
  assert.equal(s.produced, s.placed + s.rejects + s.inflight);
  assert.equal(s.placed, s.cartons * 24 + s.laneFills[0] + s.laneFills[1]);
  assert.ok(s.mainPass >= s.subPass && s.subPass >= s.placed);
  assert.ok(s.laneFills.every(n => n >= 0 && n < 24));
  assert.ok(s.pending >= 0); return s;
}
function check(name, run) { run(); results.push({ name, passed: true }); }
check('Luồng bình thường: 80 chai trong 8 giây, 2 thùng hoàn tất', () => {
  const m = new ConveyorModel(); m.advance(8000); const s = invariant(m);
  assert.equal(s.produced, 80); assert.equal(s.cartons, 2); assert.equal(s.placed, 51);
  assert.equal(s.rejects, 0); assert.equal(s.late, 0); assert.deepEqual(s.laneCartons, [1, 1]);
});
check('Hạn ACK: đúng 100 ms vẫn đạt; 110 ms bị loại và hình thành backlog', () => {
  const ontime = new ConveyorModel(); ontime.setLatency(100); ontime.advance(8000);
  assert.equal(invariant(ontime).late, 0); assert.equal(ontime.snapshot().rejects, 0);
  const slow = new ConveyorModel(); slow.setLatency(110); slow.advance(8000); const s = invariant(slow);
  assert.ok(s.late > 0); assert.ok(s.pending > 2); assert.equal(s.placed, 0); assert.ok(s.rejects > 0);
});
check('Ba loại lỗi áp dụng một lần cho các chai kế tiếp và hàng đợi vẫn hồi phục', () => {
  const m = new ConveyorModel(); m.inject('mainFail'); m.inject('duplicate'); m.inject('plcFail');
  m.advance(8000); const s = invariant(m); assert.equal(s.faults.length, 0); assert.ok(s.rejects >= 3);
  assert.equal(m.products.get(70)?.kind, 'normal'); assert.ok(s.placed > 0); assert.ok(s.pending <= 1);
});
check('Kết quả không phụ thuộc chia nhỏ bước thời gian hoặc tốc độ dựng hình', () => {
  const a = new ConveyorModel(), b = new ConveyorModel(); a.inject('plcFail'); b.inject('plcFail');
  a.advance(10000); for (let i = 0; i < 1000; i++) b.advance(10);
  assert.deepEqual(invariant(a), invariant(b));
});
check('Reset xóa backlog, lỗi đã lên lịch và bộ đếm; trả cấu hình về mặc định', () => {
  const m = new ConveyorModel(); m.setLatency(500); m.setInterval(50); m.advance(10000); m.inject('duplicate');
  assert.ok(m.snapshot().pending > 50); m.reset(); const s = invariant(m);
  assert.equal(s.time, 0); assert.equal(s.produced, 0); assert.equal(s.pending, 0);
  assert.equal(s.latency, 30); assert.equal(s.interval, 100); assert.deepEqual(s.faults, []);
});
writeFileSync(new URL('./qa-model-results.json', import.meta.url), JSON.stringify({ scope: 'Mô hình minh họa độc lập, không phải kiểm thử production', passed: results.length, results }, null, 2));
console.log(JSON.stringify({ passed: results.length, results }, null, 2));
