**Install**
1. Download `Mubsir-…-win-x64.zip` below and extract it to a folder you keep.
2. Right-click `setup.ps1` → **Run with PowerShell** as administrator. It installs NVDA (if needed), the Mubsir add-on for NVDA, Arabic speech and text recognition, and starts Mubsir when you sign in.
3. Mubsir's setup window talks you through adding a free Google Gemini key. `START-HERE.txt` in the zip has the same steps.

Check the download against the accompanying `.sha256` file. For builds issued by the updated release workflow, verify its signed build provenance with `gh attestation verify <ZIP_PATH> -R dusk-futile/mubsir`. This is not a Windows Authenticode signature.

Requires 64-bit Windows 10 22H2 or Windows 11, a microphone and the internet.
