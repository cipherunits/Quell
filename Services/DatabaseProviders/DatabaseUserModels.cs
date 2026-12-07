using System;
using System.Collections.Generic;

namespace Quell.Services.DatabaseProviders;

public enum DatabaseAccessPreset
{
    ReadOnly,
    ReadWrite,
    DeveloperDdl,
    AdminOwner,
    Custom
}

public enum DatabaseAccountKind
{
    UserWithLogin,
    RoleOnly
}

public enum PermissionScopeMode
{
    EntireDatabase,
    SpecificTables
}

public sealed class DatabasePrincipalInfo
{
    public string Name { get; init; } = string.Empty;
    public string Host { get; init; } = "%";
    public string PrincipalType { get; init; } = "User";
    public bool CanLogin { get; init; } = true;
    public bool IsSuperUserOrOwner { get; init; }
    public bool IsLocked { get; init; }
    public List<string> AssignedRoles { get; init; } = new();
    public string RawGrantsSummary { get; init; } = string.Empty;

    public string DisplayName => string.IsNullOrWhiteSpace(Host) || Host == "%"
        ? Name
        : $"{Name}@{Host}";

    public string FullIdentity(DatabaseType dbType) => dbType == DatabaseType.MySQL
        ? $"'{Name}'@'{Host}'"
        : Name;

    public string RolesSummary => AssignedRoles.Count > 0
        ? string.Join(", ", AssignedRoles)
        : (IsSuperUserOrOwner ? "Admin / Owner" : PrincipalType);
}

public sealed class TablePrivilegeSpec
{
    public string TableName { get; init; } = string.Empty;
    public bool Select { get; set; }
    public bool Insert { get; set; }
    public bool Update { get; set; }
    public bool Delete { get; set; }

    public bool HasAny => Select || Insert || Update || Delete;
}

public sealed class UserManagementRequest
{
    public bool IsEditMode { get; init; }
    public DatabaseAccountKind AccountKind { get; init; } = DatabaseAccountKind.UserWithLogin;
    public string Username { get; init; } = string.Empty;
    public string Password { get; init; } = string.Empty;
    public string Host { get; init; } = "%";
    public string ActiveConnectionDatabase { get; init; } = string.Empty;
    public List<string> TargetDatabases { get; init; } = new();
    public DatabaseAccessPreset Preset { get; init; } = DatabaseAccessPreset.ReadOnly;
    public PermissionScopeMode ScopeMode { get; init; } = PermissionScopeMode.EntireDatabase;

    // Granular DML / DDL Privileges
    public bool AllowSelect { get; init; } = true;
    public bool AllowInsert { get; init; }
    public bool AllowUpdate { get; init; }
    public bool AllowDelete { get; init; }
    public bool AllowExecute { get; init; }
    public bool AllowCreate { get; init; }
    public bool AllowAlter { get; init; }
    public bool AllowDrop { get; init; }
    public bool AllowIndex { get; init; }
    public bool AllowReferences { get; init; }

    // Engine-specific Roles & Options
    public bool CreateServerLogin { get; init; } = true;
    public bool IncludeDefaultPrivileges { get; init; } = true;
    public bool WithGrantOption { get; init; }
    public bool ReplaceExistingPermissions { get; init; }
    public string TargetSchema { get; init; } = string.Empty;
    public List<string> SelectedEngineRoles { get; init; } = new();
    public List<TablePrivilegeSpec> TablePrivileges { get; init; } = new();
}

public sealed class PrincipalPermissionSnapshot
{
    public bool Found { get; init; }
    public bool CanLogin { get; init; } = true;
    public bool IsSuperUser { get; init; }
    public List<string> AssignedRoles { get; init; } = new();
    public HashSet<string> GrantedPrivileges { get; init; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> RawGrantLines { get; init; } = new();
    public DatabaseAccessPreset InferredPreset { get; init; } = DatabaseAccessPreset.Custom;
}

public sealed class UserOperationResult
{
    public bool Success { get; init; }
    public string Message { get; init; } = string.Empty;
    public string ExecutedSql { get; init; } = string.Empty;
}
