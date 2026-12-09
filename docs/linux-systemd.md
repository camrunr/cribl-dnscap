# Linux systemd deployment

The Linux build uses the same .NET 10 DNS decoder, OCSF mapping, SQLite queue and HTTPS bulk sender as Windows. Only the service packaging and runtime paths differ. This is a lab build; no Linux DNS host or Cribl destination has yet been exercised.

Build on a machine with the .NET 10 SDK (choose `linux-x64` or `linux-arm64` to match the host):

    dotnet test DnsCap.slnx
    dotnet publish src/DnsCap.Service/DnsCap.Service.csproj -c Release -r linux-x64 --self-contained true -p:PublishSingleFile=true -o ./publish/linux-x64

Install `tshark` and its capture dependency using the host distribution's package manager. Verify `tshark -D` lists the intended interface. Select the NIC carrying client requests, not a numeric interface index that might change. Capture uses port 53 and emits both queries and responses; encrypted DNS is outside this capture path. The service needs CAP_NET_RAW and CAP_NET_ADMIN; verify TShark/dumpcap privilege behavior under the actual distribution before production use.

As root, prepare the token file without placing a token on a command line, in Git, or in a systemd Environment directive:

    install -d -m 0700 /etc/dnscap
    install -m 0600 /dev/null /etc/dnscap/collector.conf
    editor /etc/dnscap/collector.conf

The file contains two lines, `DNSCAP_CRIBL_URL=https://YOUR-INGEST-ENDPOINT/cribl/_bulk` and `DNSCAP_CRIBL_TOKEN=YOUR-TOKEN`. Keep it mode 0600; do not use a symlink. The installer changes `/etc/dnscap` to mode 0750 (`root:dnscap`) and file ownership to `dnscap:dnscap` so the dedicated service user can read the config while keeping the directory private; subsequent upgrades accept either 0700 or 0750 on `/etc/dnscap`. Use a real HTTPS Stream HTTP/S Bulk Source endpoint and provision the actual token separately.

From the repository root, on the Linux host:

    sudo bash packaging/linux/install.sh ./publish/linux-x64 enp1s0 192.0.2.53
    sudo systemctl start dnscap.service
    systemctl status dnscap.service
    journalctl -u dnscap.service -n 50 --no-pager
    sudo -u dnscap /opt/dnscap/DnsCap.Service --inspect-queue

Replace interface and server IP with actual values. `--inspect-queue` reports `queue_count=N`. Query the resolver from a separate client over UDP and TCP, confirm service remains active and inspect the queue and actual downstream events. Validate IPv6 separately if deployed. The installer intentionally does not start the service. To upgrade, stop it first, repeat publish/install, then start and verify; keep `/var/lib/dnscap` to preserve queued events. To uninstall, stop/disable the service and remove binaries/unit manually; retain the queue and token until retention is agreed.

The systemd unit confines writes to `StateDirectory=dnscap` and restarts on failure. Its capability grant applies to the collector and its TShark child. Review privilege separation and test packet drops, long-running memory, DNS service impact, token rotation, queue recovery and destination acknowledgement in a Linux lab before production rollout. The bounded queue tracks payload bytes, not actual SQLite WAL/database disk allocation.
