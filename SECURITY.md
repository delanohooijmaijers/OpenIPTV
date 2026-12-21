# Security

## Reporting a vulnerability

Use [GitHub private vulnerability reporting](https://github.com/delanohooijmaijers/OpenIPTV/security/advisories/new). Include the affected OpenIPTV and VLC versions, the expected behavior, and a description using a synthetic fixture. Remove real provider URLs, credentials, library files, and watch history from the report.

Security fixes are published in the latest [GitHub release](https://github.com/delanohooijmaijers/OpenIPTV/releases/latest).

## Release verification

GitHub Actions builds and tests the Windows executable, publishes its SHA-256 checksum in `SHA256SUMS.txt`, and attests the build output. Releases through v1.9.0 are unsigned. The future release pipeline requires a valid Authenticode signature before publishing. See the [code signing policy](docs/code-signing.md) for enrollment status.

```powershell
Get-FileHash .\OpenIPTV.exe -Algorithm SHA256
gh attestation verify .\OpenIPTV.exe --repo delanohooijmaijers/OpenIPTV
```

## Windows SmartScreen

Windows may display **Windows protected your PC** and **Unknown publisher** when you open the GitHub download. The release executable currently has no Windows Authenticode signature. The SHA-256 checksum and GitHub attestation verify the download and its build provenance. Windows uses a separate publisher signature and reputation check. See [Microsoft's SmartScreen guidance](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation).

## Network and local data

- Artwork uses direct HTTPS connections to checked public addresses. Local and private addresses, alternate ports, redirects, and HTTP fallback are blocked. Artwork hosts still receive requests and can see your IP address. Unsupported or unavailable images use a title card.
- OpenIPTV warns before importing or playing HTTP URLs with recognized credential patterns. Accepting the warning allows those HTTP requests for that provider until you close the app. VLC handles media playback and its redirects. Prefer a provider that offers HTTPS for both the playlist and its streams.
- Playlist imports are limited to 300 MiB after decompression, 800,000 entries, and 16,384 characters per line. The merged library is capped at 800,000 entries. The optional provider catalog is streamed and limited to 64 MiB and 160,000 rows per request. Artwork is limited to 4 MiB and 4,096 pixels per axis, with a 12-megapixel cap. The player accepts PNG and JPEG artwork.
- Windows DPAPI binds protected library files to the current account. Software running as that account can decrypt them. Subtitle downloads are stored as plaintext.
- OpenIPTV uses the installed VLC engine to parse streams. Keep [64-bit VLC 3](https://www.videolan.org/vlc/download-windows.html) updated.
