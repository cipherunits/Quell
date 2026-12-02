---
name: quell-android-mobile
description: Architecture, Avalonia 12 Android entry points, trimmer/EventSource rules, SQL driver compatibility, and storage/binding rules for building and running Quell on Android and mobile devices. Use whenever modifying Quell.Android/, App.axaml.cs lifetimes, database drivers for mobile, file pickers, or Android CI/CD.
---

# Quell Android & Mobile Engineering Guide

Rules and patterns for keeping **Quell** compiling cleanly and running reliably on **Android** (`net10.0-android` + **Avalonia 12**).

---

## 1. Avalonia 12 Android Lifecycle & Entry Points

In Avalonia 12 (`Avalonia.Android 12.x`), `AvaloniaMainActivity<TApp>` and `AvaloniaSplashActivity<TApp>` are removed. Always use:

1. **`Quell.Android/AndroidApplication.cs`**:
   - Decorate with `[Application]` and inherit `AvaloniaAndroidApplication<App>`.
   - Configure `AppContext` switches in a static constructor before drivers load (`Switch.Microsoft.Data.SqlClient.DisablePerformanceCounters`, `Switch.Microsoft.Data.SqlClient.UseManagedNetworkingOnWindows`, `System.Net.Http.SocketsHttpHandler.Http3Support=false`).
   - Override `CustomizeAppBuilder(AppBuilder builder)` and call `.WithInterFont()` + `HardwareGraphicsService.Instance.ConfigureAppBuilder(configured)`.
2. **`Quell.Android/MainActivity.cs`**:
   - Inherit non-generic `AvaloniaMainActivity` with `MainLauncher = true` and `WindowSoftInputMode = SoftInput.AdjustResize`.
3. **`App.axaml.cs`**:
   - Support **`IActivityApplicationLifetime`** (Avalonia 12 Android primary lifetime) using `activityLifetime.MainViewFactory = () => new MainView { DataContext = new MainViewModel() };` in addition to `IClassicDesktopStyleApplicationLifetime` and `ISingleViewApplicationLifetime`.
   - Run `DatabaseStorageService.Instance.PreloadStartupDataAsync()` via `Task.Run(...).GetAwaiter().GetResult()` to avoid UI `SynchronizationContext` deadlocks.

---

## 2. Project, Manifest & Theme Rules (`Quell.Android`)

- **Minimum SDK**: `SupportedOSPlatformVersion` must be **`23`** or higher (`androidx.lifecycle.lifecycle-runtime-android` requires minSdk 23).
- **Theme**: Inherit `Theme.AppCompat.DayNight.NoActionBar` in `Resources/values/styles.xml` (`Avalonia.Android 12.1.1` ships `Xamarin.AndroidX.AppCompat`, not `Theme.MaterialComponents`).
- **RIDs & Trimming**:
  - Target `android-arm64` (`RuntimeIdentifier=android-arm64`) for APK builds, and keep `<RuntimeIdentifiers Condition="'$(IsAndroidApp)' == 'true'">android-arm64;android-x64</RuntimeIdentifiers>` in `Quell.csproj`.
  - Always set `<EventSourceSupport>true</EventSourceSupport>` and `<TrimmerRootAssembly Include="..." RootMode="All" />` (`RootMode="All"` is required by `Microsoft.Android.Sdk.ILLink.targets` to avoid `MSB4096`) for `Microsoft.Data.SqlClient`, `System.Configuration.ConfigurationManager`, `System.Diagnostics.Tracing`, `System.Diagnostics.DiagnosticSource`, `Npgsql`, `MySqlConnector`, `Microsoft.Data.Sqlite`, `Dapper`, and `Quell`. Stripping `EventSource` or reflection causes `TypeInitializationException` on Android Release APKs.
- **Permissions**: Include `INTERNET`, `ACCESS_NETWORK_STATE`, and `android:usesCleartextTraffic="true"` in `AndroidManifest.xml`.

---

## 3. Mobile Runtime Rules (Bindings, Storage, Files & DBs)

- **Never use `$parent[Window]` in shared components**: Always bind to **`$parent[TopLevel]`**, and propagate `MainView.DataContext` to `TopLevel` inside `MainView.axaml.cs` (`OnAttachedToVisualTree` & `OnDataContextChanged`) when `TopLevel is not Window`.
- **Android Storage URIs (`content://`)**: Never access `IStorageFile.Path.LocalPath` directly; always use `StorageFileResolver.ResolveReadableFilePathAsync(...)` or `StorageFileResolver.ResolveWritableFilePath(...)` in `Services/StorageFileResolver.cs`.
- **Bundled Assets**: Never assume `Assets/*` exist on disk via `AppDomain.CurrentDomain.BaseDirectory`; fall back to `Avalonia.Platform.AssetLoader.Open(new Uri("avares://Quell/Assets/..."))`.
- **SQL Server on Android**:
  - Windows Integrated Authentication (`IntegratedSecurity=true`) is unsupported on Android; guard with `OperatingSystem.IsAndroid()` in `SqlServerDatabaseProvider` and hide Windows Auth in `ConnectDatabaseModalViewModel`.
  - Unwrap nested exceptions with `DatabaseExceptionFormatter.Format(...)` and warn users when `localhost` / `127.0.0.1` is used on a physical phone.
- **Desktop Window Chrome**: Hide Minimize/Maximize/Close buttons in `NavbarComponent` via the `single-view-mode` class whenever `TopLevel.GetTopLevel(this) is not Window`.
