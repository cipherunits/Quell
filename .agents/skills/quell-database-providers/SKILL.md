---
name: quell-database-providers
description: Guidelines for Quell's multi-database provider architecture (MSSQL, PostgreSQL, MySQL, SQLite), connection string construction, Android compatibility guards, and deep exception formatting. Use whenever adding, debugging, or modifying database providers or connection flows.
---

# Quell Multi-Database Providers & Diagnostics

Defines patterns for implementing and maintaining `IDatabaseProvider` engines (`SqlServerDatabaseProvider`, `PostgreSqlDatabaseProvider`, `MySqlDatabaseProvider`, `SqliteDatabaseProvider`) and `DatabaseSessionService`.

---

## 1. Provider Contract & Registry

- All engines implement `IDatabaseProvider` in `Services/DatabaseProviders/` and register in `DatabaseProviderRegistry`.
- Supported `DatabaseType` values: `MSSQL`, `PostgreSQL`, `MySQL`, `SQLite`.
- Keep connection timeouts clamped (`3..30s`) and execute `TestConnectionAsync` / `CreateOpenConnectionAsync` off the UI thread (`ConfigureAwait(false)`).

---

## 2. Cross-Platform & Android Guards

- **Windows Authentication (`MSSQL`)**:
  - `IntegratedSecurity=true` (SSPI/Kerberos) is unsupported on Android.
  - Guard in `SqlServerDatabaseProvider.BuildConnectionString` when `OperatingSystem.IsAndroid()`, and keep `ConnectDatabaseModalViewModel.SupportsWindowsAuth` false on Android.
- **SQLite File Paths**:
  - Support `:memory:` and physical files picked via `StorageFileResolver.ResolveReadableFilePathAsync(...)` (handling Android `content://` URIs).

---

## 3. Exception Unwrapping & User Diagnostics

- Always pass caught exceptions through `DatabaseExceptionFormatter.Format(ex, config)` before returning `ConnectionTestResult` or setting UI `StatusMessage`.
- `DatabaseExceptionFormatter` recursively unwraps `TypeInitializationException`, `AggregateException`, `TargetInvocationException`, and `InnerException` chains so root causes (TLS, missing runtime switches, auth errors, socket failures) are never masked.
- When `OperatingSystem.IsAndroid()` and `Server` is `localhost`, `127.0.0.1`, or `.`, surface the LAN IP / `10.0.2.2` tip automatically.
