# cribl-dnscap build status

The .NET 10 SDK (10.0.402) was installed and verified on the Windows Server 2022 EC2 DNS mule (i-0026cbbdbeaac138a) under C:\dnscap-tools\dotnet. A matching local SDK was unpacked under the agent scratch directory to run tests without uploading code to EC2. Current source is in `src/DnsCap`, test project in `tests/DnsCap.Tests`, and a worker-service project skeleton in `src/DnsCap.Service`.

The source currently implements a preliminary JSON DNS normalizer, configurable count aggregation, a durable SQLite event queue, and an HTTPS NDJSON batch sender. These are individually tested but are not yet wired into a running collector. The service project remains the template heartbeat worker. There has been no deployed collector or packet capture on the mule.

Build/test on this Mac while its scratch SDK exists:

    DOTNET_ROOT=/Users/jon/.hermes/cache/scratch/dnscap-dotnet /Users/jon/.hermes/cache/scratch/dnscap-dotnet/dotnet test DnsCap.slnx

Windows SDK sanity check through SSM:

    & 'C:\dnscap-tools\dotnet\dotnet.exe' --list-sdks

Important open items before a live capture: Npcap is installed and its service is Running; TShark 4.6.9 enumerates the Ethernet 2 NPF adapter. A live 18-second capture observed 120 packets and a sanitized two-event EK fixture from the independent client's query/response is under `tests/fixtures/`. The normalizer now parses the actual nested EK field layout and ISO timestamps (tested); stdout/stderr process supervisor; service integration and Windows packaging; the Stream Source URL and token are now provided for testing; endpoint is configurable via `DNSCAP_CRIBL_URL` and `DNSCAP_CRIBL_TOKEN` (never check the token into source); Cribl test Source responded `{"message":"success","count":1}` for one probe event and sender acknowledgements now require count match; aggregation crash persistence; queue disk limit, poison/retry handling, monitoring and security hardening. Do not store Cribl tokens in a checked-in file. The EC2 stop safeguard remains scheduled independently.
