import { readFileSync } from 'fs';

const pipeline = JSON.parse(readFileSync(process.argv[2], 'utf8'));
const code = pipeline.conf.functions.find(f => f.id === 'code').conf.code;
const run = new Function('__e', code);

// Cribl's Code function only supports ES2015; newer syntax fails with an
// unspecific "syntax error" on import. Reject the common offenders.
for (const token of ['??', '?.']) {
  if (code.includes(token)) {
    console.log(`Pipeline code contains "${token}", which is not ES2015 — Cribl will reject it`);
    process.exit(1);
  }
}

const sort = o => Array.isArray(o) ? o.map(sort)
  : o && typeof o === 'object' ? Object.fromEntries(Object.keys(o).sort().map(k => [k, sort(o[k])]))
  : o;
const canon = o => JSON.stringify(sort(o));

let failures = 0, total = 0;
for (const line of readFileSync(process.argv[3], 'utf8').split('\n').filter(Boolean)) {
  const { wrapper, expected } = JSON.parse(line);
  total++;
  const __e = structuredClone(wrapper);
  run(__e);
  if (__e.__dnscap_drop) { console.log('UNEXPECTED DROP:', wrapper._raw); failures++; continue; }
  if (__e._time !== expected.time / 1000) {
    console.log('WRONG _time:', __e._time, 'expected', expected.time / 1000, 'for', wrapper._raw);
    failures++; continue;
  }
  delete __e._time; // verified above; Cribl-internal, not part of the OCSF body
  if (!/^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/.test(__e.metadata?.uid ?? '')) {
    console.log('BAD UID:', __e.metadata?.uid); failures++; continue;
  }
  __e.metadata.uid = expected.metadata.uid; // regenerated per event; only shape is comparable
  if (canon(__e) !== canon(expected)) {
    failures++;
    console.log('MISMATCH:', wrapper._raw);
    console.log('  expected:', canon(expected));
    console.log('  actual:  ', canon(__e));
  }
}

// Drop behavior: unparseable line and missing hostname must be flagged
for (const raw of ['garbage', '2026-10-18T01:00:43.177Z query udp 1.2.3.4:5 -> 1.2.3.5:53 txid=1 -']) {
  const __e = { _raw: raw, _time: 1792285900 };
  run(__e);
  if (__e.__dnscap_drop !== true) { console.log('SHOULD HAVE DROPPED:', raw); failures++; }
}

console.log(`${total - failures}/${total} events match${failures ? '' : ' — parity OK'}`);
process.exit(failures ? 1 : 0);
