---
name: quell-test-on-change
description: Mandatory engineering workflow requiring xUnit tests to be written, updated, and executed whenever production code in Quell is added or modified, before committing and pushing on a new topic branch. Use whenever implementing features, fixing bugs, refactoring Services/Models/ViewModels/Components, or preparing changes for git commit and push.
---

# Quell Test-on-Change & Safe Branch Push Workflow

Ensures every code change in **Quell** is backed by automated xUnit tests in `tests/Quell.Tests/`, verified green locally, and committed/pushed safely on a **new** topic branch following `quell-git-workflow`.

---

## 1. When This Skill Applies

Apply this workflow whenever any production file is added or modified under:
- `Models/`
- `Services/` (including `DatabaseProviders/`, `DemoData/`, `Terminal/`)
- `ViewModels/`
- `Components/` (logic extracted into pure/headless helpers where possible)
- `App.axaml.cs`, `Program.cs`, or `Quell.csproj`

Pure documentation/comment-only changes do not require new tests, though running existing tests is still recommended if workflows or build configs change.

---

## 2. Mandatory Test-Writing Rules

1. **Test Before/With Every Change:**
   - For **bug fixes**: write a failing regression test first that reproduces the exact bug (or crash/null/edge case), confirm it fails, apply the minimal fix, and verify it passes.
   - For **new features**: write unit tests covering the happy path, boundary/empty/null inputs, and at least one integration test when interacting with SQLite or a live database provider.
   - Keep pure parsing, filtering, ranking, formatting, and validation logic decoupled from Avalonia UI controls so xUnit can verify exact outputs without requiring a window or dispatcher loop.
2. **Match Existing Test Structure (`tests/Quell.Tests/`):**
   - Mirror the source path (e.g., `Services/FooService.cs` -> `tests/Quell.Tests/Services/FooServiceTests.cs`, `ViewModels/BarViewModel.cs` -> `tests/Quell.Tests/ViewModels/BarViewModelTests.cs`).
   - Add `[Collection("GlobalState")]` whenever a test touches static singletons (`DatabaseStorageService.Instance`, `DatabaseSessionService.Instance`, `DatabaseMetadataService.Instance`, `SqlKeywordsService.Instance`, `ThemeService.Instance`, or `QUELL_DB_PATH`).
3. **Database Isolation (Critical):**
   - Never touch the user's real `%AppData%\Quell\quell.db`.
   - Use `TempDirectoryScope`, `EnvDbPathScope`, and `TestDatabaseFactory` from `tests/Quell.Tests/TestInfrastructure.cs` (`TestModuleInitializer.cs` already redirects `QUELL_DB_PATH` per test process).
   - Always dispose temporary files and disconnect/clear shared caches (`DatabaseMetadataService.Instance.ClearAllCaches()`, `DatabaseSessionService.Instance.DisconnectAllAsync()`, `SqlKeywordsService.Instance.ClearActiveTables()`) in `Dispose()`.
4. **Avoid UI Dispatcher Deadlocks:**
   - Do not invoke commands that block on `Dispatcher.UIThread.InvokeAsync(...)` inside headless xUnit tests without an active dispatcher loop.

---

## 3. Verification Gate (Must Pass Before Commit)

1. Run the targeted test class while iterating:
   ```powershell
   dotnet test tests/Quell.Tests/Quell.Tests.csproj -c Release --filter "FullyQualifiedName~<TestClassName>" --verbosity minimal
   ```
2. Run the full test suite before committing:
   ```powershell
   dotnet test tests/Quell.Tests/Quell.Tests.csproj -c Release --no-restore --verbosity minimal
   ```
   - Use `-c Release` so builds do not fail on a file lock if the user has `bin\Debug\net10.0\Quell.exe` running. Never kill the user's running `Quell.exe`.
   - All tests must pass (`Failed: 0`). Never skip, suppress, or weaken failing assertions just to make CI green.
3. Report the exact passed/failed/skipped counts honestly in the final response.

---

## 4. Commit & Push on a New Branch

Follow `quell-git-workflow` and `commit-branch`:

1. **Never commit or push directly to `dev`, `beta`, or `main`.**
2. Inspect current git status and existing branches:
   ```powershell
   git branch --show-current
   git branch -a
   git status --short
   git diff --stat
   ```
3. Confirm no stray artifacts (`TestResults/`, `bin/`, `obj/`, `*.db`, `.env`, credentials) are staged.
4. Create a new non-colliding topic branch following `<type>/<short-kebab-summary>` (`feat`, `fix`, `test`, `refactor`, `chore`, `docs`, `perf`, `style`):
   ```powershell
   git checkout -b <type>/<short-kebab-summary>
   git add -A
   git commit -m "<type>(<scope>): <imperative summary>"
   ```
5. Push the new branch with upstream tracking (when pushing is requested or part of the task):
   ```powershell
   git push -u origin <type>/<short-kebab-summary>
   ```
6. Verify clean state:
   ```powershell
   git status -sb
   git log -n 1 --oneline
   ```
7. Summarize for the user:
   - Tests added/updated and exact `dotnet test` pass/fail count
   - New branch name, commit hash, commit message, and pushed remote branch
