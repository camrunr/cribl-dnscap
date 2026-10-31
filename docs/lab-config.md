# Local lab configuration file

The user chose a plaintext Windows file `C:\dnscap.txt` for the test collector endpoint and bearer token. This is a lab-only convenience; the file must remain outside the project, should not be uploaded as an artifact, and should have an ACL restricted to the account running the collector. Do not log or display its token.

Format (two named lines, no quotes):

    DNSCAP_CRIBL_URL=https://default.raze.jovial-chandrasekhar.cribl.cloud:20000
    DNSCAP_CRIBL_TOKEN=<bearer token>

Use Windows Notepad to create this file on the instance. Do not paste its contents into SSM commands or this conversation. The current collector does not read this file yet; it currently reads environment variables, so a file reader must be implemented and tested before the file can drive delivery.
