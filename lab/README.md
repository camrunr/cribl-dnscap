# Cribl DNSCap EC2 lab

Account: 243602015558; profile: cribl-testacct-pu; region: us-west-2.
VPC: vpc-087fc2c59a4b71b80 (Name: Cribl_POV_test); subnet: subnet-08f8438b1e242c7a2.
Windows DNS: i-0026cbbdbeaac138a, private IP 172.31.19.60, SG sg-0fbd6a9a7078f2493, Windows Server 2022; 50-GiB encrypted gp3 root.
Linux client: i-08b810e3def0004e6, private IP 172.31.24.89, SG sg-07d6e79311efd08f2, Amazon Linux 2023; 16-GiB encrypted gp3 root.
Both use SSMDefault instance profile (AmazonSSMManagedInstanceCore only), IMDSv2 required. Instances have public IPs solely for outbound SSM/package access; no public ingress. Windows SG permits inbound TCP/UDP 53 only from the client SG; client SG has no ingress. Security group egress is default unrestricted.

24-hour one-shot local-only stop job: 8a68e2f7aa44, scheduled 2026-10-18 16:05 PDT. The job is not a hard guarantee: it relies on Hermes cron, AWS credentials, and the gateway remaining available. Manually stop both instance IDs if the job fails or credentials expire. Stopping does not delete EBS volumes/security groups or stop storage charges.

Verified 2026-10-17: both EC2 instance status checks passed and both SSM agents Online. Microsoft DNS role and standalone `collector.test` zone installed. `dns.collector.test` resolves to 172.31.19.60 from the Windows host. From the independent Linux client, UDP A/AAAA/TXT and TCP A queries returned DNS replies; A answer is 172.31.19.60. No capture driver, TShark, collector service, Cribl Source, or downstream destination is installed/configured yet.

Bootstrap script: `lab/bootstrap-dns.ps1`. It currently has lab-specific client/server IPs; parameterize before reuse. Windows DNS setup warned no OS-static IP was configured: the primary private IP is attached through EC2 DHCP and can change after stop/start. Reserve a specific private IP on future recreation, or update zone/firewall and client tests after restart.

Next: approve Npcap installation/license terms, install Npcap/TShark, prove capture of client UDP/TCP requests and responses, then build/test the service and configure a separate Cribl test endpoint with protected credentials. The revised PLAN.md asks for aggregations and response capture; the older requests-only acceptance item is stale and needs reconciliation.
