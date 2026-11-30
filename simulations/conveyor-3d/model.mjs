// Đồng hồ cố định 5 ms: kết quả không phụ thuộc tốc độ dựng khung hình.
export const FAULT_LABELS = { mainFail: 'Lỗi camera chính', duplicate: 'Mã trùng', plcFail: 'Mất ACK PLC' };
export class ConveyorModel {
  constructor() { this.reset(); }
  reset() {
    this.time = 0; this.remainder = 0; this.interval = 100; this.latency = 30;
    this.nextSpawn = this.interval; this.nextId = 1; this.nextLane = 0;
    this.products = new Map(); this.faults = []; this.plcQueue = []; this.plcActive = null;
    this.lanes = [0, 0]; this.laneCartons = [0, 0]; this.lastCartonAt = [-Infinity, -Infinity];
    this.seen = new Set(); this.lastCode = 'SP-000000'; this.events = []; this.eventId = 0;
    this.lastMainAt = -Infinity; this.lastSubAt = -Infinity; this.lastRejectAt = -Infinity;
    this.counts = { produced: 0, mainPass: 0, subPass: 0, rejects: 0, cartons: 0, placed: 0, late: 0 };
    this.log('Sẵn sàng · Cấp 1 chai mỗi 100 ms, đóng thùng 24 chai.');
  }
  log(text, level = 'info') {
    this.events.unshift({ id: ++this.eventId, time: this.time, text, level });
    this.events.length = Math.min(this.events.length, 8);
  }
  setInterval(value) { this.interval = Math.max(50, Math.min(500, Number(value))); this.nextSpawn = this.time + this.interval; }
  setLatency(value) { this.latency = Math.max(0, Math.min(500, Number(value))); }
  inject(kind) {
    if (!FAULT_LABELS[kind]) throw new Error('Loại lỗi không hợp lệ.');
    this.faults.push(kind); this.log(`Đã lên lịch: ${FAULT_LABELS[kind].toLowerCase()} cho chai kế tiếp.`, 'warn');
  }
  advance(milliseconds) {
    this.remainder += milliseconds;
    while (this.remainder >= 5) { this.remainder -= 5; this.tick(); }
  }
  spawn(at) {
    const id = this.nextId++, kind = this.faults.shift() || 'normal';
    const product = { id, born: at, kind, code: `SP-${String(id).padStart(6, '0')}`, main: false, sub: false, decided: false, result: null, lane: null, job: null };
    this.products.set(id, product); this.counts.produced++;
  }
  decide(product, accepted, reason) {
    if (product.decided) return;
    product.decided = true; product.result = accepted ? 'pass' : 'reject'; product.reason = reason;
    if (accepted) product.lane = this.nextLane++ % 2;
  }
  startNextPLC(startAt) {
    if (this.plcActive || !this.plcQueue.length) return;
    const job = this.plcQueue.shift(); job.started = Math.max(startAt, job.enqueued);
    job.doneAt = job.started + (job.noAck ? Math.max(250, job.latency) : job.latency);
    this.plcActive = job;
  }
  tick() {
    this.time += 5;
    while (this.nextSpawn <= this.time) { this.spawn(this.nextSpawn); this.nextSpawn += this.interval; }
    for (const p of this.products.values()) {
      const age = this.time - p.born;
      if (!p.main && age >= 600) {
        p.main = true; this.lastMainAt = this.time;
        if (p.kind === 'duplicate') p.code = this.lastCode;
        p.valid = p.kind !== 'mainFail' && p.kind !== 'duplicate' && !this.seen.has(p.code);
        if (p.valid) { this.seen.add(p.code); this.lastCode = p.code; this.counts.mainPass++; }
        else this.log(`Chai #${p.id}: ${p.kind === 'duplicate' ? `mã trùng ${p.code}` : 'camera chính không đọc được mã'}.`, 'error');
      }
      if (!p.sub && age >= 1100) {
        p.sub = true; this.lastSubAt = this.time;
        if (p.valid) this.counts.subPass++;
        const job = { product: p, enqueued: this.time, deadline: this.time + 100, latency: this.latency, noAck: p.kind === 'plcFail', done: false };
        p.job = job; this.plcQueue.push(job);
      }
    }
    this.startNextPLC(this.time);
    // ACK đúng 100 ms vẫn hợp lệ; hoàn tất ACK trước khi kiểm tra deadline.
    while (this.plcActive && this.plcActive.doneAt <= this.time) {
      const job = this.plcActive; job.done = true; this.plcActive = null;
      if (!job.noAck && job.doneAt <= job.deadline) this.decide(job.product, job.product.valid, job.product.valid ? 'Đạt' : 'Mã không hợp lệ');
      else if (!job.product.decided) { this.counts.late++; this.decide(job.product, false, job.noAck ? 'Mất ACK PLC' : 'Trễ ACK PLC'); }
      const finished = job.doneAt; this.startNextPLC(finished);
    }
    for (const p of this.products.values()) {
      if (p.job && !p.decided && this.time >= p.job.deadline) {
        this.counts.late++;
        this.decide(p, false, p.job.noAck ? 'Mất ACK PLC' : 'Trễ ACK quá 100 ms');
        this.log(`Chai #${p.id}: ${p.reason.toLowerCase()}, chuyển sang khay loại.`, 'warn');
      }
      const age = this.time - p.born;
      if (p.result === 'reject' && age >= 1700 && !p.diverted) { p.diverted = true; this.lastRejectAt = this.time; }
      if (p.result === 'reject' && age >= 2200) { this.counts.rejects++; this.products.delete(p.id); }
      else if (p.result === 'pass' && age >= 2900) {
        this.counts.placed++; this.lanes[p.lane]++;
        if (this.lanes[p.lane] === 24) {
          this.lanes[p.lane] = 0; this.laneCartons[p.lane]++; this.counts.cartons++;
          this.lastCartonAt[p.lane] = this.time;
          this.log(`Thùng ${p.lane ? 'B' : 'A'}-${String(this.laneCartons[p.lane]).padStart(3, '0')} hoàn tất · 24 chai hợp lệ.`);
        }
        this.products.delete(p.id);
      }
    }
  }
  snapshot() {
    return { ...this.counts, time: this.time, pending: this.plcQueue.length + (this.plcActive ? 1 : 0), inflight: this.products.size,
      laneFills: [...this.lanes], laneCartons: [...this.laneCartons], faults: [...this.faults], interval: this.interval, latency: this.latency };
  }
}
