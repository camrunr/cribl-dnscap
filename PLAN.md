# Windows DNS Capture to Cribl Stream Implementation Plan

> **For Hermes:** Use the subagent-driven-development skill to implement this plan task-by-task, if available

**Goal:** Continuously capture client DNS traffic runing on a windows server where the collector is installed and deliver compact, individually structured JSON events in HTTP batches to Cribl Stream. The collector should be able to aggregate based on configurable metric and dimensions over a specified time window to reduce the amount of data sent upstream for analysis, although raw 1:1 delivery is also allowed.

**Architecture:** A Windows service on the DNS server supervises TShark/Npcap capture of inbound client DNS queries, normalizes decoded DNS messages, commits events to a bounded durable local queue, and independently uploads batches over authenticated HTTPS with JSON payload. Packet capture must never wait on HTTP delivery. Server placement is confirmed; initially we are targting Microsoft DNS Server but we should be able to handle any captured DNS traffic regardless of platform. For Microsoft DNS, analytical ETW is an optional input alternative to evaluate, not a prerequisite for packet capture.

**Tech Stack:** Proposed production wrapper for Windows: C# on a supported .NET LTS runtime with Windows Service integration; Wireshark command-line tools (TShark, optionally dumpcap); Npcap; SQLite durable queue; Cribl Stream HTTP/S Bulk API Source. For Linux, assume the same stack as much as possible, and integrate with systemd for service management. Python is an acceptable prototype alternative if an existing managed Python deployment makes packaging easier. As long as we can instantiate the collector as a native service on the system

---

## Feasibility and confidence

- High confidence for a useful prototype capturing ordinary UDP/TCP DNS actually visible to the selected Windows interfaces and delivering it to Stream. Windows capture and DNS dissection have documented building blocks.[1][3] Cribl documents JSON bulk ingestion.[6]
- Good, conditional confidence for continuous production operation: depends on measured query rate, server headroom, driver/EDR approval, capture permissions, network reachability, and an agreed loss/outage policy. No target Windows system has been inspected or benchmarked.
- Coverage is client DNS traffic reaching this DNS server, not every lookup across the network. Client-side cache hits, hosts-file resolution, and clients using another resolver never reach it. Queries answered from this DNS server's own cache still arrive and are in scope. Ordinary passive capture cannot decode encrypted DNS without plaintext or relevant secrets; DoH carries DNS over HTTPS.[8]
- No evidence-based numerical probability is available. Do not present a percentage as a measured likelihood.
- Planning estimate only, assuming one accessible test server and a test Stream endpoint: several working days for a limited proof of concept; roughly one to three weeks for a hardened single-server service. Organizational approvals, high-volume tuning, and fleet packaging can dominate that estimate.

## Assumptions and scope

Proposed first release:

- Collector installed directly on a Windows DNS server. No SPAN/TAP or unrelated-host capture is required for traffic addressed to this server. Exact OS version, Server Core/Desktop Experience, DNS implementation, and whether it is a domain controller remain unknown.
- Ordinary DNS on UDP and TCP port 53; IPv4 and IPv6.
- Preserve repeated queries as separate observations; do not deduplicate merely by query name or transaction ID.
- Include requests and responses in the capture and optional aggregations
- Primary event stream: inbound client standard queries directed to the DNS service on its listening addresses/port, identified by transport endpoints plus DNS query/opcode flags. Exclude outbound upstream recursion/forwarding from the client-query stream; optionally emit it separately with an explicit observation-leg label. Do not use the query flag alone: both legs carry query messages. Include client requests answered by this DNS server's cache.
- No continuous retention of raw PCAP required by default. Short, protected diagnostic capture is optional and requires explicit policy approval.
- HTTPS delivery rather than unencrypted HTTP; validate server certificates, but allow for an unverified TLS option
- An external Stream ingestion Source is the receiving endpoint. A Stream Destination is the output after routing/processing, not the listener the program posts to.
- Passive observation only: this is not a DNS proxy, inline resolver, firewall, or traffic-modifying tool.

## Input selection on the confirmed DNS server

The requested packet-capture path remains the primary plan. Capture on every relevant listening NIC/address; include loopback only if local clients are in scope. Validate virtual/NIC-team behavior and avoid duplicate observations. No network mirroring is required for client traffic that actually arrives at this server.

### Optional alternative if this is Microsoft DNS Server

Evaluate DNS analytical ETW events if avoiding a capture driver is desirable. Microsoft documents query/response activity, fields such as QNAME/QTYPE/XID, and ETW consumer support. Standard DNS Audit logs track configuration changes and are not a per-query replacement. Analytical events are disabled by default; logging impact must be measured.[5]

Benefits: avoids Npcap dependency and its capture-driver/packaging questions, while using the DNS service's own observations.

Caveat: DNS analytical logging uses ETL and has special live/circular-log reading behavior. Do not assume that a normal Windows Event Log subscription, or simply entering the channel into Cribl Edge, will continuously read it. Cribl Edge documents JSON Windows Event Log collection generally, but the DNS analytical path must be proven on the selected release. A dedicated ETW consumer may be necessary.[5][9]

Do not choose legacy verbose DNS debug-file logging as the always-on default; Microsoft warns it can be resource intensive and recommends temporary diagnostic use.[5]

### Capture permissions and loopback

Select the DNS server's actual listening physical/virtual NICs and loopback where local-client queries are required. Npcap provides loopback capture; access restrictions depend on installer settings.[3][4] Application-server-only and mirrored-sensor deployment branches are out of scope.

## Proposed packet-capture architecture

Selected interfaces -> Npcap/TShark -> DNS normalizer -> durable local event queue -> independent HTTP batch uploader -> Stream HTTP/S Bulk Source -> pipeline/route -> chosen destination.

### Capture and decoding

- Use command-line TShark rather than leaving the Wireshark GUI running. TShark supports live capture and decoded output; dumpcap provides capture-to-file, rotation, and capture statistics.[1][2]
- Apply an efficient capture filter for ordinary DNS transport, then a DNS display/decode filter for queries and answers. Capture filters and display filters differ; live display filtering adds processing cost.[1]
- Do not filter only UDP: TCP DNS, retransmission, fragmentation, and reassembly need explicit test coverage.
- Do not perform network-name resolution on any captured data so telemetry does not cause extra DNS lookups and avoids resolver latency in the decoder.
- Pin a known compatible TShark version and explicit field selection; do not depend on a developer's GUI preferences or localized summary text.
- Prefer streamed selected fields, with correct escaping/multiple-value handling, then serialize the application's own compact schema. Alternatively normalize TShark EK output, removing Elasticsearch action/index records rather than treating every line as a DNS event. TShark documents EK as Elasticsearch bulk-oriented newline-delimited JSON; regular JSON output is a different format.[1]
- Use packet-output flushing for streaming. Keep stderr diagnostics separate and drain both subprocess streams to avoid deadlocks.[1]
- Supervise the subprocess; alert/retry on driver unavailability, interface changes, decoder failure, and missing expected traffic. An idle server is not necessarily a failed capture: use heartbeats and controlled probes, not silence alone.
- Benchmark long-lived TShark memory and TCP state. Session resets/restarts may bound state but create coverage/reassembly gaps; make those explicit rather than silently recycling the process.

### Alternative for heavier loads: dumpcap plus decoders

- Keep capture lightweight and decode finalized, rotated PCAPNG files independently. dumpcap supports closed-file-name notifications, capture-buffer tuning, and per-interface statistics.[2]
- File rotation must not silently overwrite unprocessed captures. A ring buffer is bounded diagnostic retention, not automatically a durable delivery queue; dumpcap explicitly overwrites old files when its ring wraps.[2]
- Isolated file decoding loses TCP/IP reassembly context across boundaries. Prove a cross-boundary handling design before choosing this path, or explicitly narrow the supported scope. Do not describe naive independent chunk decoding as complete TCP DNS coverage.
- Account for raw capture storage in addition to JSON spool storage, and restrict file access/retention.

### JSON event contract

Define, document, and version the following proposed fields; no payload/code is being generated yet:

- schema_version; stable event_id; sensor_id; capture_session_id.
- _time from capture timestamp, plus collector host, capture interface, and observation leg.
- source/destination IP and port; transport; address family.
- DNS transaction ID; opcode; relevant flags.
- questions array with original query name, numeric query type/class, and optionally readable names.
- Capture truncation/parse quality where relevant.

Preserve original query names; any lowercased or IDNA-derived form should be a separate normalization. Preserve multiple questions without independently flattening parallel TShark arrays and losing their relationships. Missing/invalid values should produce measured error handling, not invented data. Native packet capture alone does not provide dependable process or user attribution.

### Durable queue and delivery

- Commit events to an on-disk queue before they become eligible for delivery. Define transaction/fsync boundaries: events not yet durably committed remain a crash-loss window.
- Uploader runs independently of capture with bounded memory and batch limits by elapsed time, event count, and UTF-8 byte size.
- Suggested initial tuning, not product limits: flush at one second, 1,000 events, or 1 MiB of uncompressed data, whichever occurs first. Split oversized events/batches safely and tune after measurement.
- Use Stream HTTP/S Bulk API Source with /cribl/_bulk at its configured worker endpoint. Send one JSON event per line in an NDJSON batch, not an undocumented top-level JSON array. Cribl explicitly recommends batching multiple newline-delimited events.[6]
- Reuse HTTP connections; set connect/read deadlines; verify certificates; store the source token using Windows-protected secret storage rather than source files or logs.
- Optionally gzip batches with Content-Encoding: gzip, which the Source supports.[6]
- Confirm exact authorization-header syntax, expected response body, acceptance/error semantics, proxy limits, and source configuration during integration; retrieved docs redact some authentication examples.
- Only acknowledge/remove queued events after confirmed successful ingestion according to the selected API response contract. Do not assume every HTTP 2xx means every record was accepted without testing the endpoint.
- Retry transient connection failures, timeouts, rate limiting, and retryable server errors using bounded exponential backoff with jitter. Respect Retry-After where supplied.
- Treat authorization failures as operator-action problems; treat invalid records as quarantined poison events; split on request-size rejection. Avoid either infinite hot retries or deleting the rest of a good batch.
- Expect at-least-once delivery from the durable-queue boundary, not exactly-once capture. An accepted request whose response is lost can be resent. Stable event IDs permit downstream deduplication if required; Cribl is not assumed to deduplicate automatically.
- HTTP ingestion success is not proof of final destination delivery. Validate the complete pipeline separately; consider Stream persistent queues to protect against downstream outages, but these do not replace the sender's spool during loss of connectivity to Stream.[6]

### Resource and failure policy

- Separate maximum RAM, event-queue disk quota, optional PCAP quota, and diagnostic-log quota.
- Reserve OS disk space; monitor queue depth/bytes/oldest age and capture/decode/drop/retry counters.
- Size spool from measured event rate x serialized bytes/event x required outage duration, plus overhead/headroom.
- Illustrative arithmetic only: 1,000 queries/second at 500 bytes/event produces 0.5 MB/second, 43.2 GB/day, and 1.8 GB for a one-hour outage before overhead. A twofold headroom allowance makes that 3.6 GB. Responses and raw PCAP are not included. This is not a benchmark or sizing commitment.
- At queue capacity, use an explicitly approved drop-newest or drop-oldest policy, increment durable loss counters, and alert. If loss is unacceptable, reserve more storage or provide an additional durable sink. Do not stall the DNS service or allow unrestricted system-disk growth.
- No finite spool can guarantee zero loss through unlimited outages, and no passive capture guarantees zero packet loss under overload.

## Windows operation and security requirements

- Administrator approval to install the capture driver/tools; verify the exact target OS, architecture, NICs, virtualization, Server Core constraints, and EDR policy.
- Service starts at boot without interactive login, has recovery actions, and shuts down gracefully. Prevent orphaned TShark children and concurrent duplicate instances.
- Prefer least privilege. If Npcap uses admin-only access, its documentation allows SYSTEM and built-in Administrators; do not depend on a UAC prompt for an unattended service. Isolate the privileged capture portion from the uploader where practical.[3]
- Treat the collector as noncritical to DNS availability: failures must not take down name resolution. Driver changes on a domain controller require conservative change management.
- NIC identity must use stable identifiers rather than discovery-list position.
- Use synchronized host clocks and UTC timestamps.
- Allow outbound access to the actual Stream worker ingestion endpoint/port, including proxy and TLS trust rules. The management API is not the ingest endpoint.
- Review sensitivity of internal names, client addresses, and TXT/query content. Protect local queue/captures via ACLs and approved disk encryption; define retention, redaction, and access control.
- Review Npcap license and Wireshark packaging before fleet distribution. Npcap documents a general five-install free-use cap with exceptions for copies used only with named tools including Wireshark, plus separate redistribution/internal-use licensing and OEM-only silent installation. Whether a custom TShark-wrapper deployment meets an exception needs an actual license review, not an assumption.[3][4]

## Implementation phases and future file layout

Project directory: `cribl-dnscap`. Paths below are relative to this directory; implementation files have not been created.

### Phase 1 — Requirements and dependency gate

Planned files: docs/requirements.md, docs/architecture.md, docs/privacy-and-retention.md.

1. Confirm the DNS software implementation and whether this DNS server is also a domain controller; server placement is already settled.
2. Confirm exact OS, peak traffic, query/response needs, and monitored interfaces.
3. Approve capture/ETW permissions, dependency installation, licensing, and sensitive-data handling.
4. Define healthy-path latency, outage buffer duration, loss policy, and downstream event contract.
5. Select packet capture or ETW only after proving the relevant input behavior.

Verification: signed-off scope and a test host with the required permissions; no application changes yet.

### Phase 2 — Capture-only proof

Planned files: docs/capture-validation.md, tests/fixtures/README.md, approved sanitized DNS fixture captures.

1. Install approved capture dependencies in a lab after approval.
2. Enumerate and select interfaces; generate controlled UDP/TCP IPv4/IPv6 queries.
3. Confirm message-level query extraction, visibility boundaries, and expected direction/leg.
4. Record query rate, CPU, memory, disk use, and capture drops.
5. Compare with DNS analytical ETW if the DNS Server role is present.

Verification: known generated client query messages can be reconciled to observations, including repeated queries answered from the DNS server's cache. Client-local cache hits, alternate-resolver traffic, and encrypted requests outside the supported plaintext scope are correctly treated as excluded. Outbound recursive/forwarded queries do not inflate client-query counts.

### Phase 3 — Schema/decoder prototype

Planned files: src/DnsForwarder/Capture/TSharkSupervisor.cs, src/DnsForwarder/Parsing/DnsNormalizer.cs, src/DnsForwarder/Models/DnsEvent.cs, docs/event-schema.md, tests/DnsForwarder.Tests/Parsing/DnsNormalizerTests.cs.

For each implementation unit: add failing tests first, confirm failure, implement minimally, confirm pass, then review.

Test cases: A/AAAA/PTR/SRV/TXT, multiple questions, IDNA/escaped names, malformed messages, IPv6, TCP message segmentation/coalescing/retransmission, fragmented UDP, truncated captures, nonquery DNS operations, and output-format changes.

Verification: deterministic compact events with no Elasticsearch action-record leakage and no fabricated fields.

### Phase 4 — Queue, batching, and HTTPS

Planned files: src/DnsForwarder/Storage/EventQueue.cs, src/DnsForwarder/Delivery/BatchBuilder.cs, src/DnsForwarder/Delivery/HttpBatchSender.cs, tests/DnsForwarder.Tests/Storage/EventQueueTests.cs, tests/DnsForwarder.Tests/Delivery/BatchBuilderTests.cs, tests/DnsForwarder.Tests/Delivery/HttpBatchSenderTests.cs.

Use test-first development for queue commits/recovery, stable IDs across retries, byte-aware batching, auth/TLS handling, retries/quarantine, and disk-full policy.

Verification: sender outage does not block capture; committed events survive restart; bounded memory/disk; ambiguous acknowledgements produce identifiable duplicates rather than silent deletion.

### Phase 5 — Stream integration and service packaging

Planned files: src/DnsForwarder/Program.cs, src/DnsForwarder/Worker.cs, src/DnsForwarder/Configuration/CollectorOptions.cs, tests/DnsForwarder.Tests/Service/SupervisorTests.cs, docs/cribl-integration.md, docs/windows-service-runbook.md, packaging/install-service.ps1.

1. Configure a test Stream HTTP/S Source with token/TLS, route, and downstream test destination after separate approval.
2. Verify individual JSON events, timestamps, and field mapping after NDJSON/gzip ingestion.
3. Exercise authentication failure, connection outage, size rejection, invalid records, receiver backpressure, and downstream destination outage.
4. Package service boot/recovery/shutdown behavior and secret provisioning.
5. Run a soak test and document upgrade/rollback/uninstall.

Verification: boot without login, child-process recovery, real downstream evidence, and no DNS-service degradation beyond the agreed budget.

## Acceptance tests before production

- Reconcile a controlled workload below the selected capacity to inbound client observations and downstream event IDs. Explicitly account for transport retransmission and observation legs; include DNS-server cache-hit requests and exclude client-local cache hits. Exercise both forwarding and recursion to verify they are not double-counted as client queries.
- Requests-only scope verified for both UDP and TCP, IPv4 and IPv6.
- Network outage of the agreed buffer duration; all durably queued events recovered on reconnect, with duplicates identified.
- Kill decoder, collector, and HTTP connection at queue/ack boundaries; reboot Windows; verify restart, queue preservation, and measured precommit/capture gaps.
- Test invalid credentials, untrusted certificates, token rotation, invalid JSON, oversized payloads, and full local/receiver queues.
- Confirm payloads contain no secrets and local files have intended ACLs.
- Verify healthy-path latency against agreed goal; proposed initial goal is within five seconds under normal load, not an achieved result.
- Sustained and burst loads at the actual target rate, plus a multi-day soak; measure capture drops, decoder lag, memory growth, queue growth, host CPU, and impact on DNS latency/error rate.
- No silent drops: any capture, parse, queue-capacity, or quarantine loss is counted and visible.

## Open questions

1. Which DNS implementation runs on this Windows DNS server, and is it also a domain controller?
2. Which Windows Server release and deployment type, and can Npcap/TShark be installed?
3. Peak query rate and monitored NICs? One server or a fleet?
4. Queries only, or responses/answers/latency as well? Is process/user attribution required?
5. Required outage buffering and acceptable loss/duplication policy?
6. Stream Cloud vs on-prem/hybrid, available ingest port/proxy/TLS requirements, and final destination/schema?

## Recommendation

Proceed with a bounded lab proof on a DNS server rather than writing a custom packet parser. Placement is confirmed: capture inbound client DNS on the server itself, without network mirroring, and exclude or separately label its upstream queries. Prove TShark/Npcap visibility and throughput, including server-cache hits. If the implementation is Microsoft DNS Server, analytical ETW is an optional potentially simpler dependency path, without assuming ordinary event-log tailing is sufficient. The difficult work is reliable unattended operation and honest coverage/loss accounting, not JSON serialization or the HTTP POST.

## EC2 build and test lab

### Current access status

Read-only checks confirmed AWS CLI and Terraform are installed on the current Mac. The checked profiles are not currently authenticated: default and cribl-testacct-pu report expired/invalid SSO sessions; Lab-Power-POC reports InvalidClientTokenId. Successful identity verification, account selection, regional discovery, and permission checks are prerequisites before provisioning. No EC2 resources have been created and no account IAM/network settings have been changed.

The local check did not find dotnet or pwsh on PATH. Implementation would require an approved SDK installation or a Windows/cloud build runner with the SDK; this is not necessary for planning or initial AWS identity discovery.

### Recommended minimal lab

- One Windows EC2 server using an official AWS Windows Server AMI, preferably the same Windows release as production. AWS documents Windows Server AMIs including 2022 and 2025; AMI and instance compatibility must be resolved in the selected region, not hardcoded.[12]
- Microsoft DNS Server role installed as a standalone DNS server, without Active Directory initially. Microsoft documents standalone role installation; a domain controller is not a prerequisite for a DNS capture proof.[13] If production is AD-integrated, add a later isolated AD validation stage before claiming production equivalence.
- Initial sizing recommendation: a general-purpose x86-64 instance with roughly 2 vCPUs and 8 GiB RAM, encrypted gp3 storage, and a bounded separate spool allowance. This is a functional-test starting point, not a high-QPS sizing commitment. Avoid CPU-credit-dependent burstable instances for sustained performance benchmarks.
- A small second EC2 instance as an independent DNS client/load generator in the same lab network. Linux is sufficient for protocol-level tests; use a Windows client for Windows-specific behavior. External-client traffic must cross the server NIC rather than relying only on local loopback tests.
- Fixed private DNS-server address, scoped lab security groups, and matching Windows Firewall rules allowing UDP/TCP 53 only from the test client(s). No public DNS listener and no public RDP exposure. IPv6 tests require an explicitly enabled dual-stack lab network, appropriate client addressing, routes, and security rules; an IPv4-only lab cannot validate IPv6.
- Isolated test zone such as collector.test with known A/AAAA/CNAME/TXT records and controlled missing names. Optional upstream forwarding for cache/forwarding tests. Explicitly direct test clients to the Windows resolver; do not alter account/VPC-wide DHCP DNS settings.
- Keep Windows management name resolution independent of experimental DNS changes so failed DNS configuration does not strand Systems Manager.
- Manage through AWS Systems Manager Run Command/PowerShell; AWS documents CLI-driven remote configuration.[10] Use a narrowly scoped instance profile or an already-approved management setup; Systems Manager requires instance permissions.[11] Do not enable account-wide Default Host Management Configuration merely to build this isolated lab.
- Verify SSM Agent online, instance IAM permissions, outbound HTTPS/endpoint connectivity, and host clock before installing DNS. Private instances need approved NAT/proxy/VPC-endpoint routing for the relevant services; VPC endpoints alone do not provide arbitrary access to a public Cribl endpoint or software downloads.
- Provision and DNS configuration are scriptable; Npcap installation may require a user-driven GUI session when the selected license does not permit silent installation. Do not promise fully unattended dependency setup with the free installer.[3][4] Private SSM-mediated RDP may be needed for this step; use the credential vault if a password form is involved.
- A separate Cribl test HTTP/S Source and downstream test sink with known schema, TLS, and token. Optional artifact bucket/logging must be narrowly permissioned and must not expose credentials or raw production DNS data.
- Tag everything by project/owner and record resource IDs, costs, stop/cleanup procedures. Stop compute when idle; volumes, public IPv4, NAT, endpoints, and stored artifacts may still cost money. Confirm teardown scope and any data retention before deleting resources.

### Future implementation artifacts

Add these to this project only after approval:

- infra/ec2-lab/main.tf, variables.tf, outputs.tf: repeatable scoped lab infrastructure.
- lab/bootstrap-dns.ps1: role installation, test zone, explicit firewall/listener configuration, health verification.
- lab/README.md: authentication, dependency/license steps, client commands, cleanup.
- tests/integration/: query generation, collector assertions, retry/outage/reboot tests, and downstream reconciliation.
- docs/lab-results.md: actual instance/AMI IDs, versions, workload rates, metrics, event reconciliation, and unresolved coverage gaps.

### Build and validation sequence

1. Select AWS profile/account, region, approved VPC/subnet, Windows release, test endpoint, budget, and maximum running duration. Reauthenticate the selected profile and verify STS identity before any write.
2. Inspect permissions/quotas/network read-only; select current regional AMIs and compatible instances; present a concrete billable-resource proposal for approval. Required permissions depend on reuse vs creation and include EC2 actions, SSM commands, and permission to pass the approved instance role.
3. After approval, provision the server and test client. Read back exact resource IDs/state and verify both are SSM-managed before claiming readiness.
4. Install/configure standalone Windows DNS; verify DNS service running and successful queries from the independent client. Confirm UDP/TCP reachability and authoritative test-zone results.
5. Install approved Npcap/TShark dependencies; prove capture sees the client traffic on the intended NIC and does not double-count server forwarding. Stop here for a capture-only checkpoint if application implementation has not been approved.
6. After separate application-build approval, build/test the service components, deploy a versioned artifact, connect the test Stream Source, and verify actual downstream events.
7. Functional tests: A/AAAA/PTR/TXT/CNAME and NXDOMAIN; UDP and TCP; repeated server-cache-hit requests; upstream forwarding; multiple clients; NIC selection; IPv6 only when lab networking supports it. Request-only events do not themselves establish NXDOMAIN/result codes, so verify DNS responses independently or add response scope.
8. Reliability tests: block only the collector's Stream egress (not SSM access), restore it, restart service/decoder, reboot server, rotate token, and fill a bounded test spool. Reconcile durable events and identifiable duplicates; measure any capture/precommit gaps.
9. Performance tests: agreed bounded traffic at realistic sustained and burst QPS, with matched baseline vs collector-enabled DNS latency/error rate and CPU/memory/disk measurements. Run an agreed multi-day soak only within the approved cost/runtime budget.
10. Record actual acceptance results and cleanup/stop resources with read-back verification. EC2 proves operation on the chosen AWS virtual NIC, not every production NIC/EDR/AD environment; perform a final production-like validation before rollout.

### Inputs needed before launch

- AWS profile/account and successful reauthentication.
- Region plus permission to reuse or create an isolated VPC/subnet/security groups and an SSM role.
- Windows production version and whether AD-integrated/domain-controller behavior needs later validation.
- Approved lab spend/runtime and whether the client can be Linux.
- A Cribl test ingest endpoint/token provisioned through protected credential handling.
- Approval for Npcap licensing/installation and, separately, collector implementation.

## Sources

[1] https://www.wireshark.org/docs/man-pages/tshark.html
[2] https://www.wireshark.org/docs/man-pages/dumpcap.html
[3] https://npcap.com/guide/npcap-users-guide.html
[4] https://npcap.com/guide
[5] https://learn.microsoft.com/en-us/windows-server/networking/dns/dns-logging-and-diagnostics
[6] https://docs.cribl.io/stream/sources-https.md
[8] https://www.rfc-editor.org/rfc/rfc8484.html
[9] https://docs.cribl.io/edge/sources-windows-event-logs.md
[10] https://docs.aws.amazon.com/systems-manager/latest/userguide/run-command.html
[11] https://docs.aws.amazon.com/systems-manager/latest/userguide/setup-instance-permissions.html
[12] https://docs.aws.amazon.com/ec2/latest/windows-ami-reference/winserver-ami-changes.html
[13] https://learn.microsoft.com/en-us/windows-server/networking/dns/quickstart-install-configure-dns-server
