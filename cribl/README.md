# Cribl Stream pipeline: DnsCap raw → OCSF

`dnscap-raw-to-ocsf.json` rebuilds the same OCSF 1.8.0 DNS Activity (`class_uid` 4003) events the
agent produces in `ocsf` mode, from the lightweight raw output (`DNSCAP_OUTPUT_FORMAT=raw`). Use it
to offload OCSF mapping from a busy resolver: the agent only captures and dumps text lines; Cribl
Stream does the mapping.

It is a line-for-line port of `src/DnsCap/OcsfDnsActivity.cs` (plus a parser for the
`src/DnsCap/RawDnsText.cs` line format). **If either C# file changes, update the Code function
here to match.**

> **ES2015 only.** Cribl's Code function and filter expressions support the ECMAScript 2015 spec.
> Newer syntax (`??`, `?.`, `**`, object spread) is rejected with an unspecific "syntax error"
> on import/save. The parity harness rejects `??` and `?.` automatically; the full check is
> `acorn.parse(code, { ecmaVersion: 2015 })`.

## Deploy

1. On the resolver, add to `collector.conf`:

   ```text
   DNSCAP_OUTPUT_FORMAT=raw
   ```

2. In Cribl Stream: **Processing > Pipelines > Add Pipeline > Advanced Mode (JSON)** and paste the
   contents of `dnscap-raw-to-ocsf.json` (or commit it to `groups/<group>/local/cribl/pipelines/`).

3. Attach the pipeline to the Route (or as a pre-processing pipeline on the HTTP Source) that
   receives the DnsCap `/cribl/_bulk` traffic. The Code function's filter
   (`class_uid == null && typeof _raw === 'string'`) makes it a no-op for agents still sending
   OCSF directly, so mixed fleets are fine during rollout.

4. To preview: open the pipeline, **Sample Data > Paste**, paste `sample-raw-events.ndjson`, and
   select the `ndjson` event breaker.

## What the agent sends in raw mode

Each queued event is a small NDJSON wrapper around one text line per DNS query/response:

```json
{"_time": <event epoch seconds, ms precision>, "transmit_time": <send epoch ms>,
 "sensor_id": "...", "capture_session_id": "...", "capture_interface": "...",
 "_raw": "2026-10-18T01:00:43.177Z query udp 172.31.24.89:54189 -> 172.31.19.60:53 txid=16397 dns.collector.test IN A"}
```

`_time` is the event (capture) time in epoch seconds with millisecond precision; the send attempt
is stamped separately in `transmit_time`. The pipeline consumes the wrapper fields
(`metadata.product.uid`, `metadata.transmit_time`, `unmapped.capture_*`) and deletes them, leaving
only OCSF fields plus `_time` set to the event time. Wrappers from agents built before
`transmit_time` existed (send time in `_time`, capture time in `capture_time`) are handled too.

## Functions

| # | Function | Purpose |
|---|---|---|
| 1 | Code | Parse the raw line; build the full OCSF 4003 record (endpoint client/server swap, type/class names, `packet_uid` ushort/hex parsing, rcode normalization incl. TSIG/Reserved/Unassigned ranges, `additional_questions`, `unmapped.*`) |
| 2 | Drop | Remove events the agent itself would have dropped: unparseable lines or no query hostname (`OcsfDnsActivity.Map` throws on those) |

A single Code function is used instead of Evals because the mapping needs branching
(query/response swap), loops (questions/answers), and lookup tables (rcode, type, class) — as
Evals it would be ~15 chained functions and much harder to keep in sync with the C# source.

## Known differences vs. agent-side OCSF

- `metadata.uid` is a fresh UUIDv4 generated in the pipeline (the agent's event GUID is not in the
  raw line).
- An answer value containing a literal comma (possible in TXT rdata) is split into multiple
  `answers[].rdata` entries, because the raw line joins answers with commas.
- Control characters in names/answers were already replaced with spaces by the agent's raw
  formatter.

## Parity verification

The pipeline's Code function was verified byte-for-byte (modulo `metadata.uid`) against
`OcsfDnsActivity.Map` using the repo's tshark fixture plus synthetic edge cases (hex/overflow
txid, multi-question, IPv6, tcp, TSIG/Reserved/Unassigned rcodes, TXT with spaces, drop cases).
Harness: `parity/parity.cs` (a .NET file-based script generating `{wrapper, expected}` pairs via
the real agent code) and `parity/parity.mjs` (runs the pipeline's Code function against them).
Re-run after changing either side:

```bash
bash cribl/parity/run-parity.sh   # needs .NET 10 SDK + node
```
