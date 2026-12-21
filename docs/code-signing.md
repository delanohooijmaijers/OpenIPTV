# Code signing policy

OpenIPTV is preparing to use free code signing from [SignPath.io](https://signpath.io/), with a certificate from the [SignPath Foundation](https://signpath.org/). Enrollment is required before the first signed release. Windows will show **SignPath Foundation** as the publisher of binaries signed through this program.

The [repository owner](https://github.com/delanohooijmaijers) is responsible for release source changes, review of outside contributions, and approval of release signing requests. SignPath requires multi-factor authentication for contributors and manual approval of each signing request. [SignPath Foundation terms](https://signpath.org/terms)

GitHub Actions builds and tests the source at the release tag. The signing configuration permits only the OpenIPTV executable and requires matching Windows product metadata. The release workflow checks the Authenticode signature, publisher, and timestamp before producing checksums and a build attestation from the signed file. It publishes only the signed output.

## What OpenIPTV sends over the network

- The app requests playlists, provider metadata, and streams as needed to import and play your library. The provider receives the relevant URLs and any account details in them.
- Poster requests go to public HTTPS artwork hosts. Those hosts can see your IP address and the requested image.
- With automatic subtitles enabled and a language selected, the app may send a cleaned title to Cinemeta and an IMDb ID, season, and episode to OpenSubtitles via Stremio. These services can see your IP address. Disable automatic downloads under **Settings → Playback languages**.
- Watch positions, favorites, and settings are stored locally. See the [security policy](../SECURITY.md) for storage details.

## Owner setup

1. Apply for the [SignPath Foundation open-source program](https://signpath.org/apply) as the repository owner. The executable is built from this MIT-licensed repository and uses the separately installed VLC engine.
2. After approval, link the project to the GitHub.com trusted build system. Restrict signing to this repository and its release workflow. Create an artifact configuration with slug `openiptv-exe` using [signpath-artifact.xml](signpath-artifact.xml). Use a production signing policy that requires maintainer approval and enables Authenticode timestamping. [SignPath GitHub setup](https://docs.signpath.io/trusted-build-systems/github)
3. In the [release-signing environment](https://github.com/delanohooijmaijers/OpenIPTV/settings/environments), add the submitter token as the `SIGNPATH_API_TOKEN` environment secret. Set `SIGNPATH_ORGANIZATION_ID`, `SIGNPATH_PROJECT_SLUG`, and `SIGNPATH_SIGNING_POLICY_SLUG` as environment variables. Enter the token directly in GitHub.
4. Push a fresh release tag in `vMAJOR.MINOR.PATCH` format and approve the signing request in SignPath. Existing release assets keep their original hashes. The release job stops if signing or verification fails.

## Verify a release

```powershell
Get-AuthenticodeSignature .\OpenIPTV.exe | Format-List Status, SignerCertificate, TimeStamperCertificate
Get-FileHash .\OpenIPTV.exe -Algorithm SHA256
gh attestation verify .\OpenIPTV.exe --repo delanohooijmaijers/OpenIPTV
```

For signed releases, Authenticode should report `Valid` and the signer should be **SignPath Foundation**. Compare the SHA-256 with the checksum file from that same release. Windows also uses SmartScreen reputation, so it may show a prompt for an unfamiliar download with a valid signature. [Microsoft SmartScreen guidance](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation)
