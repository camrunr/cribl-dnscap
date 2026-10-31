# Current collector wiring (lab)

The collector worker now starts TShark on the configured interface, reads EK newline records, discards index records, parses inbound client DNS queries/responses, writes raw JSON to a SQLite queue, and independently posts batches when a Cribl endpoint/token is configured. The endpoint and token are supplied through `DNSCAP_CRIBL_URL` and `DNSCAP_CRIBL_TOKEN`; no token is stored in this project.

The Windows mule (i-0026cbbdbeaac138a) currently has a capture-only process from the first trial: PID 7256 running `C:\dnscap-tools\collector\DnsCap.Service.dll`, TShark PID 6636. It has no Cribl credentials. An independent Linux client generated successful UDP and TCP DNS requests; an on-host inspection of its SQLite queue returned `queue_count=20`, proving the process captured and normalized both sides of the test traffic. The newer build at `C:\dnscap-tools\collector-next\DnsCap.Service.dll` replayed the saved capture and exited cleanly with `queue_count=40` on its separate replay queue. A test-process stop must be coordinated with the user; never kill the DNS service.

The user's confirmation of Cribl test posts applies to earlier disposable probes, not to this running capture-only worker. No service credential has been installed on EC2, no end-to-end worker post has been verified, and the collector has not been registered as a Windows service. Retry/backpressure controls, bounded on-disk database size, poison-event handling, aggregate-window durability, and target-load tests remain incomplete. Treat this as a lab prototype, not a production deployment.

Local test command while the scratch SDK exists:

    DOTNET_ROOT=/Users/jon/.hermes/cache/scratch/dnscap-dotnet /Users/jon/.hermes/cache/scratch/dnscap-dotnet/dotnet test DnsCap.slnx --verbosity quiet

The 24-hour EC2 stop job 8a68e2f7aa44 remains scheduled. It relies on valid AWS credentials and Hermes cron, and its local-only output is not delivered in this CLI session.
