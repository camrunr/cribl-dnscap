# cribl-dnscap

Passive DNS capture collector for Windows and Linux DNS servers. On Windows it reads the **Microsoft-Windows-DNSServer ETW analytic provider** directly (no packet capture stack); on Linux it wraps `tshark` (EK JSON output). Both paths normalize client DNS queries and responses into **OCSF 1.8.0 DNS Activity** (`class_uid: 4003`), buffer events in a local SQLite queue (batched transactional writes), and ship gzip-compressed NDJSON batches over HTTPS to a **Cribl Stream HTTP/S Bulk Source**, draining back-to-back whenever a backlog exists.

> **Status: Test / Evaluation Release**
> - Supports **raw event mode only** (1:1 OCSF 1.8.0 query and response events; windowed aggregation is not yet enabled).
> - ETW capture (Windows default) observes the client-facing leg of the local DNS Server role (lookup events 256/257/258); recursion legs, zone transfers, and dynamic updates are excluded, and encrypted DNS (DoH/DoT) is out of scope.
> - tshark capture (Linux default, Windows fallback via `DNSCAP_CAPTURE_SOURCE=tshark`) captures plaintext UDP/TCP DNS on port 53 addressed to a single configured DNS server IP (`DNSCAP_SERVER_IP`); outbound recursive/forwarded queries are excluded.
> - Windows service capture/delivery has been smoke-tested in an EC2 lab; Linux `systemd` packaging is included for evaluation and should be validated in a non-production lab first.

---

## Architecture

```text
Windows: DNS Server role -> ETW (Microsoft-Windows-DNSServer, keywords 0x7) -> DnsServerEtwEvents
Linux:   NIC (port 53)   -> tshark (-T ek) -> DnsNormalizer
                                                            |
                                              OcsfDnsActivity (1.8.0) or raw line
                                                            |
                                                            v
Cribl Stream (/cribl/_bulk) <-- HTTPS NDJSON Sender <-- SQLite EventQueue
```

- **Decoupled capture and delivery:** Packet capture writes to the durable local SQLite queue (`WAL` mode) and never waits on HTTP uploads.
- **OCSF 1.8.0 output:** Emits `activity_id: 1` (`type_uid: 400301`) for queries and `activity_id: 2` (`type_uid: 400302`) for responses, with `metadata.transmit_time` stamped at send time. See [`docs/ocsf-1.8-mapping.md`](docs/ocsf-1.8-mapping.md).
- **At-least-once delivery:** Batches up to 1,000 events or 1 MB per POST. Non-200 HTTP responses and transport failures retain queued rows and retry with exponential backoff (1s to 30s).

---

## Prerequisites

### Cribl Stream
- An **HTTP/S Bulk API Source** reachable from the DNS server over HTTPS (default path `/cribl/_bulk`) with a bearer auth token.
- The certificate presented by the Cribl endpoint must be trusted by the host OS trust store.

### Windows DNS Server
- Windows Server 2019/2022/2025 (x64) with the **DNS Server role** installed
- Nothing else: the default ETW capture source consumes the `Microsoft-Windows-DNSServer` analytic provider `{EB79061A-A566-4698-9119-3ED2807060E7}` through a real-time trace session (keywords `0x7`: `QUERY_RECEIVED | RESPONSE_SUCCESS | RESPONSE_FAILURE`). You do **not** need to enable the Analytical event log channel — the service starts its own session.
- Only if you opt into `DNSCAP_CAPTURE_SOURCE=tshark` (e.g., to watch a non-Microsoft resolver on the same host): **Wireshark / TShark** (default path: `C:\Program Files\Wireshark\tshark.exe`) and **Npcap** running (`Get-Service npcap` -> `Running`; Npcap's free license is interactive/non-OEM — review licensing before fleet deployment).
- No separate .NET runtime is needed when using a **self-contained** publish.

### Linux DNS Server
- Linux (`x64` or `arm64`) with `systemd`
- `tshark` installed via the distribution package manager (e.g., `apt install tshark` or `dnf install wireshark-cli`)
- No separate .NET runtime is needed when using a **self-contained** publish.

---

## Building from Source

Requires the **.NET 10 SDK** on the build machine.

Run tests first:

```bash
dotnet test DnsCap.slnx
```

Publish a **self-contained single-file** binary for your target OS:

```bash
# Windows x64
dotnet publish src/DnsCap.Service/DnsCap.Service.csproj \
  -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true \
  -o ./publish/win-x64

# Linux x64
dotnet publish src/DnsCap.Service/DnsCap.Service.csproj \
  -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true \
  -o ./publish/linux-x64

# Linux arm64
dotnet publish src/DnsCap.Service/DnsCap.Service.csproj \
  -c Release -r linux-arm64 --self-contained true -p:PublishSingleFile=true \
  -o ./publish/linux-arm64
```

---

## Windows Installation (Windows Service)

Run all commands in an **elevated PowerShell** prompt. The default capture source on Windows is **ETW** (`Microsoft-Windows-DNSServer` analytic provider), so no capture interface, server IP, TShark, or Npcap is needed.

### 1. Create the secret configuration file

Create `C:\ProgramData\DnsCap\collector.conf` (do **not** pass tokens on the command line or store them in Git):

```text
DNSCAP_CRIBL_URL=https://YOUR-CRIBL-WORKER:10080/cribl/_bulk
DNSCAP_CRIBL_TOKEN=YOUR-BEARER-TOKEN
```

*(If you omit `/cribl/_bulk` and pass only `https://host:port`, the collector automatically appends `/cribl/_bulk`.)*

Optionally add `DNSCAP_OUTPUT_FORMAT=raw` to emit each DNS query or response as a single plain-text line (delivered in the `_raw` field, alongside `sensor_id`, `capture_session_id`, and `capture_interface`; `_time` carries the event time in epoch seconds with millisecond precision, and `transmit_time` the send attempt in epoch milliseconds) instead of OCSF DNS Activity JSON:

```text
2026-10-18T01:00:43.177Z query udp 172.31.24.89:54189 -> 172.31.19.60:53 txid=16397 dns.collector.test IN A
2026-10-18T01:00:43.179Z response udp 172.31.19.60:53 -> 172.31.24.89:54189 txid=16397 dns.collector.test IN A rcode=0 answers=172.31.19.60
```

Raw mode offloads OCSF mapping from the resolver: the [`cribl/`](cribl/) directory ships a Cribl Stream pipeline (`dnscap-raw-to-ocsf.json`) that rebuilds the identical OCSF 4003 events in Stream instead.

### 2. Install and start the service

```powershell
.\packaging\install-service.ps1 -PublishDirectory .\publish\win-x64 -Start
```

The installer:
- Verifies the DNS Server role is present (ETW mode) and validates the config file (rejecting symlinks/reparse points).
- Restricts ACLs on `C:\ProgramData\DnsCap` and `collector.conf` to `SYSTEM` and `Administrators`.
- Installs the `DnsCap` Windows Service (`Automatic` startup, automatic restart recovery on failure). The service runs as `LocalSystem`, which has the privileges required to start a real-time ETW session.
- Only sets `DOTNET_ROOT` if you explicitly pass `-DotnetRoot` (not needed for self-contained builds).

To use packet capture instead of ETW, pass `-CaptureSource tshark -ServerIp 192.0.2.53 -CaptureInterface '\Device\NPF_{YOUR-ADAPTER-GUID}'` (find the GUID with `& 'C:\Program Files\Wireshark\tshark.exe' -D`); the installer then also validates TShark and Npcap.

### 3. Verify, inspect queue, upgrade, and uninstall

```powershell
# Service status
Get-Service DnsCap

# Check queued (undelivered) events
$env:DNSCAP_QUEUE_PATH = 'C:\ProgramData\DnsCap\events.db'
& 'C:\Program Files\DnsCap\DnsCap.Service.exe' --inspect-queue

# View recent service logs (Application Event Log)
Get-EventLog -LogName Application -Source DnsCap -Newest 30

# Upgrade (preserves queued events in C:\ProgramData\DnsCap\events.db)
Stop-Service DnsCap
.\packaging\install-service.ps1 -PublishDirectory .\publish\win-x64 -Start

# Uninstall
Stop-Service DnsCap
sc.exe delete DnsCap
# Optionally remove C:\Program Files\DnsCap and C:\ProgramData\DnsCap
```

---

## Linux Installation (systemd)

See [`docs/linux-systemd.md`](docs/linux-systemd.md) for additional notes.

### 1. Identify the capture interface

```bash
tshark -D
```

Choose the interface name receiving client DNS traffic (e.g., `eth0` or `enp1s0`), not a numeric index.

### 2. Create the secret configuration file

As `root`:

```bash
install -d -m 0700 /etc/dnscap
install -m 0600 /dev/null /etc/dnscap/collector.conf
```

Write two lines to `/etc/dnscap/collector.conf`:

```text
DNSCAP_CRIBL_URL=https://YOUR-CRIBL-WORKER:10080/cribl/_bulk
DNSCAP_CRIBL_TOKEN=YOUR-BEARER-TOKEN
```

Optionally add `DNSCAP_OUTPUT_FORMAT=raw` to emit one plain-text line per DNS query/response instead of OCSF JSON (see the Windows section above for the line format).

### 3. Install and start the service

From the repository root:

```bash
sudo bash packaging/linux/install.sh ./publish/linux-x64 enp1s0 192.0.2.53
sudo systemctl start dnscap.service
```

The installer creates a dedicated `dnscap` system user, installs the binary under `/opt/dnscap`, installs `/etc/systemd/system/dnscap.service` with `CAP_NET_RAW`/`CAP_NET_ADMIN` ambient capabilities and `ProtectSystem=strict`, and grants `dnscap` read access to `/etc/dnscap/collector.conf` (`0750` on `/etc/dnscap`, `0600` on `collector.conf`).

### 4. Verify, inspect queue, upgrade, and uninstall

```bash
# Service status & logs
systemctl status dnscap.service
journalctl -u dnscap.service -n 50 --no-pager

# Check queued (undelivered) events
sudo -u dnscap /opt/dnscap/DnsCap.Service --inspect-queue

# Upgrade (preserves queued events in /var/lib/dnscap/events.db)
sudo systemctl stop dnscap.service
sudo bash packaging/linux/install.sh ./publish/linux-x64 enp1s0 192.0.2.53
sudo systemctl start dnscap.service

# Uninstall
sudo systemctl disable --now dnscap.service
sudo rm -rf /etc/systemd/system/dnscap.service /etc/systemd/system/dnscap.service.d /opt/dnscap
sudo systemctl daemon-reload
# Optionally remove /etc/dnscap and /var/lib/dnscap
```

---

## Configuration Reference

| Setting | Default (Windows) | Default (Linux) | Purpose |
|---|---|---|---|
| `DNSCAP_CONFIG_PATH` | `C:\ProgramData\DnsCap\collector.conf` | `/etc/dnscap/collector.conf` | File containing `DNSCAP_CRIBL_URL`, `DNSCAP_CRIBL_TOKEN`, and optionally `DNSCAP_OUTPUT_FORMAT` |
| `DNSCAP_CRIBL_URL` | *(from config file)* | *(from config file)* | HTTPS Cribl Stream Bulk Source URL (`/cribl/_bulk` appended if path is `/`) |
| `DNSCAP_CRIBL_TOKEN` | *(from config file)* | *(from config file)* | Bearer token for Cribl Stream Bulk Source |
| `DNSCAP_CAPTURE_SOURCE` | `etw` | `tshark` | `etw` reads the `Microsoft-Windows-DNSServer` analytic provider (Windows DNS Server role only); `tshark` captures packets on `DNSCAP_INTERFACE` |
| `DNSCAP_SERVER_IP` | *(required for tshark/replay)* | *(required for tshark/replay)* | Local DNS server listening IP (filters out outbound recursion); unused by ETW, which takes the server IP from each event's `InterfaceIP` |
| `DNSCAP_INTERFACE` | *(required for live tshark)* | *(required for live tshark)* | Explicit capture interface (`\Device\NPF_{...}` on Windows, NIC name on Linux); for ETW it only labels `capture_interface` (default `Microsoft-Windows-DNSServer`) |
| `DNSCAP_QUEUE_PATH` | `C:\ProgramData\DnsCap\events.db` | `/var/lib/dnscap/events.db` | SQLite durable queue database path |
| `DNSCAP_QUEUE_MAX_BYTES` | `100000000` (100 MB) | `100000000` (100 MB) | Max queued JSON payload bytes before dropping new events |
| `DNSCAP_BATCH_MAX_EVENTS` | `1000` | `1000` | Max events per HTTPS POST to Cribl (upper bound, not a fill target — partial batches send immediately) |
| `DNSCAP_BATCH_MAX_BYTES` | `1000000` (1 MB) | `1000000` (1 MB) | Max uncompressed NDJSON bytes per POST; raise both batch limits to push past ~2,500 QPS (fewer round trips), at the cost of larger retransmits on delivery failures |
| `DNSCAP_TSHARK_PATH` | `C:\Program Files\Wireshark\tshark.exe` | `tshark` | Path to `tshark` executable |
| `DNSCAP_SENSOR_ID` | Hostname (`MachineName`) | Hostname (`MachineName`) | Populates `metadata.product.uid` |
| `DNSCAP_AGGREGATION_MODE` | `raw` | `raw` | Only `raw` is currently supported |
| `DNSCAP_OUTPUT_FORMAT` | `ocsf` | `ocsf` | `ocsf` emits OCSF 4003 DNS Activity JSON; `raw` emits one plain-text line per query/response (sent as `_raw`; pair with the pipeline in `cribl/` to rebuild OCSF in Stream) |
| `DNSCAP_REPLAY_PATH` | *(unset)* | *(unset)* | Optional EK NDJSON file to replay once and exit (diagnostics/testing) |

Environment variables take precedence over values in `DNSCAP_CONFIG_PATH`. Never put `DNSCAP_CRIBL_TOKEN` on a command line or in a systemd unit file.

---

## Validating End-to-End Delivery

1. From a **separate client machine**, run both UDP and TCP DNS queries against your DNS server (e.g., `dig @<SERVER_IP> example.com` and `dig +tcp @<SERVER_IP> example.com`).
2. Confirm `--inspect-queue` drains to `queue_count=0`.
3. In **Cribl Stream** (Live Data capture on the HTTP/S Bulk Source and at the final destination), verify events arrive with:
   - `class_uid: 4003`, `metadata.version: "1.8.0"`, `metadata.product.name: "DnsCap"`
   - `activity_id: 1` (query) and `activity_id: 2` (response)
   - `query.hostname`, `src_endpoint.ip` (client), `dst_endpoint.ip` (DNS server), `rcode` / `answers` on responses.
4. *(Recommended)* Temporarily block outbound access to Cribl, send queries, verify `queue_count` increases, restore connectivity, and verify the backlog drains cleanly.

---

## Performance & Sizing

Capture overhead on the DNS server itself is negligible: Microsoft measures no DNS server degradation from the analytic ETW provider at ≤50,000 QPS (~5% at 100,000 QPS), and the agent never blocks the provider — if the agent falls behind, events are shed with a logged warning rather than slowing DNS resolution.

Measured on Windows Server 2022 (m6i.large, 2 vCPU, gp3 EBS) with default settings, OCSF output, delivering to a remote Cribl Stream HTTP source:

| Sustained load | Events/sec | Result |
|---|---|---|
| 2,500 QPS | 5,000 | **Zero loss** — every event delivered and acknowledged |
| 5,000 QPS | 10,000 | Capture kept up (zero ETW channel drops); ~3% shed when the default 100 MB queue quota filled because upload throughput is network-bound |

Agent cost during the soak: **~5% of one core average, ~170 MB peak working set**. All shedding is counted and logged (`Capture events dropped: queue byte quota reached`) — there is no silent loss.

Sizing guidance:

- **≤2,500 QPS:** defaults are fine.
- **Above that, or for outage buffering:** raise `DNSCAP_QUEUE_MAX_BYTES`. Budget ~800 bytes/event for OCSF (roughly half for raw format): 1,000 QPS ≈ 1.6 MB/s of queue growth when Cribl is unreachable, so 1 GB buys ~10 minutes of outage buffering at that rate.
- **Sustained rates above ~2,500 QPS:** also raise `DNSCAP_BATCH_MAX_EVENTS` / `DNSCAP_BATCH_MAX_BYTES` (e.g., `5000` / `5000000`) so each network round trip carries more events; upload throughput is round-trip-bound. Partial batches always send immediately, so larger limits do not add latency at lower rates.
- Delivery is gzip-compressed (~8–10× for DNS text), so network egress at 1,000 QPS is roughly 15–20 GB/day for OCSF; raw format is smaller still.

## Troubleshooting & Known Limitations

- **Queue stays non-zero (`queue_count > 0`):** Check logs (`Application` Event Log on Windows or `journalctl -u dnscap.service` on Linux) for HTTP status codes (e.g., `401` token mismatch, `404` wrong path, TLS trust error). Note that any non-200 HTTP response retries the same batch until resolved.
- **No events captured (`queue_count=0` and nothing in Cribl):** With ETW, confirm the DNS Server service is running and queries come from a *remote* client (events 256-258 fire on the client-facing leg), and check the Application Event Log for ETW session errors. With tshark, verify `DNSCAP_SERVER_IP` exactly matches the DNS server IP seen on `DNSCAP_INTERFACE` (including IPv6 format if using IPv6), and confirm `tshark -D` lists the configured interface.
- **ETW specifics:** The service owns the real-time session `DnsCap-DnsServer` (visible via `logman query -ets`); a stale session from a crash is taken over on restart. ETW is best-effort by design — under extreme load events can be dropped by the provider, and the agent additionally sheds (with a logged warning) if its in-memory channel of 8,192 events fills. Enabling the provider adds roughly 5% DNS server overhead at ~100k QPS per Microsoft, and none measurable at ≤50k QPS.
- **Queue disk usage:** `DNSCAP_QUEUE_MAX_BYTES` bounds serialized JSON payload bytes, not total SQLite/WAL file allocation; leave disk headroom alongside `events.db`.
- **Unsupported in this test release:** Windowed aggregation (`WindowAggregator` is not wired in), custom CA/insecure TLS flags, poison-event quarantine, and multiple `DNSCAP_SERVER_IP` values.
