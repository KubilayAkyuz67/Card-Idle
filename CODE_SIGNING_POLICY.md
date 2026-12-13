# Code Signing Policy

Free code signing provided by [SignPath.io](https://about.signpath.io/), certificate by [SignPath Foundation](https://signpath.org/).

> **Current Status:** Pending SignPath Foundation onboarding / approval. Until SignPath signing is enabled in CI, official release artifacts are produced automatically via GitHub Actions with cryptographic GitHub Build Provenance Attestations and explicitly labeled **`NotSigned`**.

---

## Team & Roles

- **Committers & Approvers:** [@KubilayAkyuz67](https://github.com/KubilayAkyuz67) (repository owner, 2FA enabled on GitHub & SignPath)
- All signed release requests require explicit manual approval by an Approver in SignPath before any signature is issued.

---

## Build Provenance & Signing Scope

1. **Automated CI Build Only:** Every release binary (`CardIdle.exe`, embedding `steam-idle.exe`) is compiled directly from public `src/` C# source files on GitHub-hosted `windows-latest` runners via `.github/workflows/build.yml` (`derle.bat`).
2. **Third-Party Dependencies:**
   - `HtmlAgilityPack.dll` (v1.11.42, MIT License) — fetched from official NuGet and SHA-256 verified before compilation.
   - `Steamworks.NET.dll` (v11.0.0, MIT License) — fetched from official Steamworks.NET GitHub release and SHA-256 verified before compilation.
   - `steam_api.dll` (Valve Steamworks SDK redistributable x86 runtime, Valve Corporation) — fetched from official Steamworks.NET standalone package, SHA-256 verified before compilation, retains its original Valve signature at runtime, and is not re-signed with SignPath certificates.

---

## Privacy Policy

This program will not transfer any information to other networked systems unless specifically requested by the user or the person installing or operating it.

- Network communication occurs strictly over TLS 1.2+ (`https://`) to official Valve/Steam endpoints (`api.steampowered.com` and `steamcommunity.com`) solely when the user initiates login, badge scanning, or optional Steam Family Sharing privacy toggling.
- No telemetry, analytics, crash-reporting servers, or third-party endpoints are contacted.
- Local session cookies and privacy lists are encrypted on the user's machine with Windows DPAPI (`DataProtectionScope.CurrentUser`) under `%LOCALAPPDATA%\SteamHayaletKart\`.

---

## Türkçe Özet

- Ücretsiz kod imzalama altyapısı **[SignPath.io](https://about.signpath.io/)** ve **[SignPath Foundation](https://signpath.org/)** politikalarına uyumlu olarak yapılandırılmıştır.
- Onay süreci tamamlanana kadar tüm resmi `.exe` çıktıları doğrudan GitHub Actions üzerinde otomatik derlenir, GitHub kriptografik derleme kanıtı (**Build Provenance Attestation**) taşır ve sürüm notlarında açıkça **`NotSigned`** olarak işaretlenir.
- İmzalama izni aktifleştiğinde her sürüm yalnızca yetkili onaylayıcı (`@KubilayAkyuz67`) tarafından manuel onaylanarak imzalanır.
