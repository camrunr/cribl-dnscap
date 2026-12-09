#!/usr/bin/env bash
set -euo pipefail

if (( EUID != 0 )); then printf 'Run as root\n' >&2; exit 1; fi
if (( $# != 3 )); then printf 'Usage: %s PUBLISH_DIRECTORY CAPTURE_INTERFACE SERVER_IP\n' "$0" >&2; exit 2; fi
publish=$1
interface=$2
server_ip=$3
if [[ ! -f "$publish/DnsCap.Service" || ! -s "$publish/DnsCap.Service" ]]; then
  printf 'Publish a self-contained linux-x64 or linux-arm64 service first (missing DnsCap.Service)\n' >&2; exit 1
fi
if [[ -z $interface || -z $server_ip || $interface == *[!a-zA-Z0-9_.:-]* || $server_ip == *[!a-zA-Z0-9:.]* ]]; then
  printf 'Interface or server IP is missing or contains unsupported characters\n' >&2; exit 1
fi
if ! command -v tshark >/dev/null; then printf 'Install tshark first\n' >&2; exit 1; fi
if [[ ! -f /etc/dnscap/collector.conf ]]; then
  printf 'Create /etc/dnscap/collector.conf with DNSCAP_CRIBL_URL and DNSCAP_CRIBL_TOKEN before installing\n' >&2; exit 1
fi
if [[ -L /etc/dnscap/collector.conf || -L /etc/dnscap ]]; then printf 'Config symlinks are not supported\n' >&2; exit 1; fi
conf_mode=$(stat -c %a /etc/dnscap/collector.conf)
dir_mode=$(stat -c %a /etc/dnscap)
if [[ "$conf_mode" != 600 || ( "$dir_mode" != 700 && "$dir_mode" != 750 ) ]]; then
  printf 'Set /etc/dnscap to 0700 (or 0750 after initial install) and collector.conf to 0600\n' >&2; exit 1
fi
if systemctl is-active --quiet dnscap.service; then
  printf 'Stop dnscap.service before upgrading\n' >&2; exit 1
fi
if ! getent group dnscap >/dev/null; then groupadd --system dnscap; fi
if ! id dnscap >/dev/null 2>&1; then
  useradd --system --gid dnscap --home-dir /var/lib/dnscap --shell /usr/sbin/nologin dnscap
fi
install -d -m 0750 -o root -g dnscap /etc/dnscap
chown dnscap:dnscap /etc/dnscap/collector.conf
install -d -m 0755 -o root -g root /opt/dnscap
cp -a "$publish"/. /opt/dnscap/
chown -R root:root /opt/dnscap
chmod 0755 /opt/dnscap/DnsCap.Service
install -m 0644 "$(dirname "$0")/dnscap.service" /etc/systemd/system/dnscap.service
install -d -m 0755 /etc/systemd/system/dnscap.service.d
printf '[Service]\nEnvironment=DNSCAP_INTERFACE=%s\nEnvironment=DNSCAP_SERVER_IP=%s\n' \
  "$interface" "$server_ip" > /etc/systemd/system/dnscap.service.d/capture.conf
chmod 0644 /etc/systemd/system/dnscap.service.d/capture.conf
systemctl daemon-reload
systemctl enable dnscap.service
printf 'Installed. Start with: systemctl start dnscap.service\n'
