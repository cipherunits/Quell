---
name: quell-git-workflow
description: Branching model, Pull Request flow, CI/CD release rules, and GitHub Pages deployment conventions for Quell (dev, beta, main, gh-pages). Use whenever creating branches, committing, opening PRs, cutting beta/stable releases, or editing docs/ and .github/workflows/.
---

# Quell Git Branching & CI/CD Workflow

Defines the mandatory 4-branch model, Pull Request promotion path, automated release triggers, and GitHub Pages website rules for **Quell**.

---

## 1. Branch Architecture

| Branch | Purpose | CI/CD Behavior (`.github/workflows/`) |
| :--- | :--- | :--- |
| **`dev`** | Active development only | Runs `verify` (`dotnet restore`, `dotnet build -c Release`, `dotnet run -- --verify`) on push & PR. Never publishes releases. |
| **`beta`** | Beta / first-release channel | On push, reads `<Version>` from `Quell.csproj`, builds Windows/Linux/macOS packages, updates `v<Version>-beta` tag, and publishes a downloadable **GitHub Pre-Release**. |
| **`main`** | Latest stable codebase | Runs `verify` on push & PR. Publishes **Stable Release** on `v*` tag push (or `workflow_dispatch`). Auto-deploys `docs/` to `gh-pages`. |
| **`gh-pages`** | GitHub Pages static site | Holds the contents of `docs/` at repository root. Updated automatically by `deploy-pages.yml` when `docs/**` changes on `main`. |

---

## 2. Promotion Flow & Branch Protection

1. **Never commit or push directly to protected branches** (`dev`, `beta`, `main`).
2. Always create a short-lived topic branch from `dev` (or the active feature branch):
   - Format: `<type>/<short-kebab-summary>`
   - Allowed `<type>`: `feat`, `fix`, `docs`, `refactor`, `style`, `chore`, `test`, `perf`
3. Promote changes strictly through Pull Requests:
   ```text
   <type>/<topic>  ──(PR)──▶  dev  ──(PR)──▶  beta  ──(PR)──▶  main
   ```
4. Never attempt to bypass repository rulesets (`GH013`) or branch protections.

---

## 3. Release & Versioning Rules

- **Version Source**: `<Version>` in `Quell.csproj` (e.g., `1.0.0`).
- **MSBuild Numeric Constraint**: `AssemblyVersion` and `FileVersion` must remain 4 numeric segments (`Major.Minor.Build.0`, e.g. `1.0.0.0`) without pre-release suffixes; only `Version`, `InformationalVersion`, tags, and installer filenames carry `-beta` / `-beta.N`.
- **Beta Releases**:
  - Merge `dev` into `beta` via PR.
  - `.github/workflows/ci-cd.yml` automatically builds all cross-platform installers (`win-x64` `.exe`/`.zip`, `linux-x64` `.deb`/`.tar.gz`, `osx-x64` & `osx-arm64` `.dmg`/`.zip`) and publishes them to the `v<Version>-beta` pre-release.
- **Stable Releases**:
  - Merge `beta` (or `dev`) into `main` via PR, then push a clean semver tag (e.g. `v1.0.0`) or run `workflow_dispatch` on `main` with `prerelease: false`.
- **Tag Naming Guard**: Never create Git tags named `dev`, `beta`, `main`, or `gh-pages`—tags with the same name as a branch cause ambiguous refspec errors (`src refspec beta matches more than one`). Always prefix release tags with `v` (e.g. `v1.0.0-beta`). If disambiguating a branch ref is ever needed, use `refs/heads/<branch>`.

---

## 4. GitHub Pages Website (`docs/`) Rules

- Keep all website source files in `docs/` (`index.html`, `styles.css`, `app.js`, `.nojekyll`, `assets/`).
- **Light Mode Only**: `docs/` must remain strictly light-mode (`color-scheme: light`) matching `Themes/LightTheme.axaml`; do not add a dark theme or dark toggle.
- Do not commit compiled application binaries or C#/XAML source files to `gh-pages`.
- Edits to `docs/` flow through `<type>/<topic> -> dev -> main`, where `.github/workflows/deploy-pages.yml` automatically publishes `./docs` to `gh-pages`.
