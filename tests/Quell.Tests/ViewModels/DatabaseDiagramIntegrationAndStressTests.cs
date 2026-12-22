using Microsoft.Data.Sqlite;
using Quell.Services;
using Quell.Services.DatabaseProviders;
using Quell.Services.DemoData;
using Quell.ViewModels;

namespace Quell.Tests.ViewModels;

[Collection("GlobalState")]
public class DatabaseDiagramIntegrationAndStressTests : IDisposable
{
    private readonly TempDirectoryScope _temp = new("quell_diag_e2e");

    public DatabaseDiagramIntegrationAndStressTests()
    {
        DiagramCacheService.Instance.ClearAll();
        DatabaseMetadataService.Instance.ClearAllCaches();
    }

    public void Dispose()
    {
        DiagramCacheService.Instance.ClearAll();
        DatabaseMetadataService.Instance.ClearAllCaches();
        DatabaseSessionService.Instance.DisconnectAllAsync().GetAwaiter().GetResult();
        _temp.Dispose();
    }

    private string CreateRichDiagramSqliteDb()
    {
        var dbPath = _temp.GetPath("diagram_rich.db");
        using var conn = new SqliteConnection($"Data Source={dbPath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            PRAGMA foreign_keys = ON;

            CREATE TABLE Roles (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Title TEXT NOT NULL UNIQUE
            );

            CREATE TABLE Employees (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                FullName TEXT NOT NULL,
                RoleId INTEGER NOT NULL,
                ManagerId INTEGER,
                FOREIGN KEY (RoleId) REFERENCES Roles(Id),
                FOREIGN KEY (ManagerId) REFERENCES Employees(Id)
            );

            -- Table with TWO parallel FKs pointing to the same Employees table
            -- plus omitted target column syntax (REFERENCES Roles)
            CREATE TABLE Tickets (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                Title TEXT NOT NULL,
                CreatedById INTEGER NOT NULL,
                AssignedToId INTEGER,
                RequiredRoleId INTEGER,
                FOREIGN KEY (CreatedById) REFERENCES Employees(Id),
                FOREIGN KEY (AssignedToId) REFERENCES Employees(Id),
                FOREIGN KEY (RequiredRoleId) REFERENCES Roles
            );

            -- Wide table (> 10 columns) to test anchor Y clamping and card height
            CREATE TABLE AuditTrail (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                C1 TEXT, C2 TEXT, C3 TEXT, C4 TEXT, C5 TEXT,
                C6 TEXT, C7 TEXT, C8 TEXT, C9 TEXT, C10 TEXT,
                ActorId INTEGER,
                FOREIGN KEY (ActorId) REFERENCES Employees(Id)
            );

            CREATE TABLE StandaloneLookup (
                Code TEXT PRIMARY KEY,
                Label TEXT NOT NULL
            );

            CREATE VIEW ActiveEmployeesView AS
                SELECT Id, FullName FROM Employees;
            """;
        cmd.ExecuteNonQuery();
        return dbPath;
    }

    [Fact]
    public async Task LiveSqlite_MetadataToDiagramPipeline_DiscoversAllTablesFksSelfRefAndParallelLanes()
    {
        var dbPath = CreateRichDiagramSqliteDb();
        var session = DatabaseSessionService.Instance;
        var metadata = DatabaseMetadataService.Instance;
        await session.DisconnectAllAsync();
        metadata.ClearAllCaches();

        var cfg = new DatabaseConnectionConfig
        {
            Id = 9501,
            DatabaseType = DatabaseType.SQLite,
            FilePath = dbPath,
            Database = "diagram_rich"
        };

        Assert.True((await session.ConnectAsync(cfg)).Success);
        var discovered = await metadata.GetTablesAsync(cfg.ConnectionKey, forceRefresh: true);
        Assert.Contains(discovered, t => t.TableName == "Tickets");
        Assert.Contains(discovered, t => t.TableName == "AuditTrail");

        var diagramTables = new List<DiagramTableItem>();
        foreach (var t in discovered.Where(x => x.IsTable))
        {
            var schema = await metadata.GetTableSchemaAsync(t.FullName, cfg.ConnectionKey, forceRefresh: true);
            Assert.NotNull(schema);

            var item = new DiagramTableItem
            {
                TableName = t.TableName,
                Schema = t.SchemaName,
                DatabaseType = cfg.DatabaseType
            };
            foreach (var c in schema!.Columns)
            {
                item.Columns.Add(new DiagramColumnItem
                {
                    ColumnName = c.Name,
                    DataType = c.FormattedDataType,
                    IsPrimaryKey = c.IsPrimaryKey,
                    IsForeignKey = c.IsForeignKey,
                    ReferencedTable = c.ForeignKey?.TargetTable,
                    ReferencedColumn = c.ForeignKey?.TargetColumn
                });
                if (c.ForeignKey != null)
                {
                    item.OutgoingRelations.Add($"{item.TableName}.{c.Name} -> {c.ForeignKey.TargetTable}.{c.ForeignKey.TargetColumn}");
                }
            }
            diagramTables.Add(item);
        }

        var vm = new DatabaseDiagramModalViewModel();
        vm.LoadTables(diagramTables, cfg.DisplayName, cfg.DatabaseType, cfg.ConnectionKey);

        // 6 expected relations:
        // Employees.RoleId -> Roles.Id
        // Employees.ManagerId -> Employees.Id (self-ref)
        // Tickets.CreatedById -> Employees.Id (parallel #1)
        // Tickets.AssignedToId -> Employees.Id (parallel #2)
        // Tickets.RequiredRoleId -> Roles.Id (omitted target col resolved to Id)
        // AuditTrail.ActorId -> Employees.Id (col index > 10 clamped)
        Assert.Equal(6, vm.Relations.Count);
        Assert.Equal(6, vm.TotalRelationsCount);

        // Self-reference routes in right gutter (startDir=1, endDir=-1)
        var selfRel = vm.Relations.Single(r => r.SourceTable.TableName == "Employees" && r.TargetTable.TableName == "Employees");
        Assert.Equal(1, selfRel.StartDirection);
        Assert.Equal(-1, selfRel.EndDirection);
        Assert.True(selfRel.MidX > selfRel.SourceTable.X + selfRel.SourceTable.Width);
        Assert.NotEqual(selfRel.StartPoint.Y, selfRel.EndPoint.Y);

        // Parallel FKs between Tickets and Employees must use DISTINCT MidX lanes
        var ticketToEmp = vm.Relations
            .Where(r => r.SourceTable.TableName == "Tickets" && r.TargetTable.TableName == "Employees")
            .ToList();
        Assert.Equal(2, ticketToEmp.Count);
        Assert.NotEqual(ticketToEmp[0].MidX, ticketToEmp[1].MidX);

        // No table overlaps another table in the same column after AutoLayout
        var byCol = vm.FilteredTables.GroupBy(t => Math.Round(t.X, 1));
        foreach (var col in byCol)
        {
            var ordered = col.OrderBy(t => t.Y).ToList();
            for (int i = 0; i < ordered.Count - 1; i++)
            {
                Assert.True(ordered[i].Y + ordered[i].Height <= ordered[i + 1].Y,
                    $"Tables {ordered[i].TableName} and {ordered[i + 1].TableName} overlap vertically!");
            }
        }

        // All geometry coordinates must be finite numbers
        Assert.All(vm.Relations, r =>
        {
            Assert.True(double.IsFinite(r.StartPoint.X) && double.IsFinite(r.StartPoint.Y));
            Assert.True(double.IsFinite(r.EndPoint.X) && double.IsFinite(r.EndPoint.Y));
            Assert.True(double.IsFinite(r.MidX));
        });

        // Parent table (Roles) should be placed left of child table (Employees)
        var roles = vm.AllTables.Single(t => t.TableName == "Roles");
        var employees = vm.AllTables.Single(t => t.TableName == "Employees");
        Assert.True(roles.X < employees.X);

        // Wide table FK column (> 10) anchor Y must stay within card height
        var auditRel = vm.Relations.Single(r => r.SourceTable.TableName == "AuditTrail");
        Assert.True(auditRel.StartPoint.Y <= auditRel.SourceTable.Y + auditRel.SourceTable.Height + 10.0);
    }

    [Fact]
    public void SchemaQualifiedRelations_AreResolvedInRebuildRelationsAndAutoLayout()
    {
        var customers = new DiagramTableItem { TableName = "Customers", Schema = "crm", DatabaseType = DatabaseType.MSSQL };
        customers.Columns.Add(new DiagramColumnItem { ColumnName = "Id", DataType = "INT", IsPrimaryKey = true });

        var orders = new DiagramTableItem { TableName = "Orders", Schema = "sales", DatabaseType = DatabaseType.MSSQL };
        orders.Columns.Add(new DiagramColumnItem { ColumnName = "Id", DataType = "INT", IsPrimaryKey = true });
        orders.Columns.Add(new DiagramColumnItem
        {
            ColumnName = "CustomerId",
            DataType = "INT",
            IsForeignKey = true,
            ReferencedTable = "crm.Customers",
            ReferencedColumn = "Id"
        });
        orders.OutgoingRelations.Add("sales.Orders.CustomerId -> crm.Customers.Id");

        // Second table using ONLY OutgoingRelations with schema-qualified target
        var invoices = new DiagramTableItem { TableName = "Invoices", Schema = "billing", DatabaseType = DatabaseType.PostgreSQL };
        invoices.Columns.Add(new DiagramColumnItem { ColumnName = "Id", DataType = "INT", IsPrimaryKey = true });
        invoices.Columns.Add(new DiagramColumnItem { ColumnName = "OrderId", DataType = "INT" });
        invoices.OutgoingRelations.Add("billing.Invoices.OrderId -> sales.Orders.Id");

        var vm = new DatabaseDiagramModalViewModel();
        vm.LoadTables([customers, orders, invoices], "MultiSchema", DatabaseType.MSSQL, "multi_schema_fk");

        Assert.Equal(2, vm.Relations.Count);
        Assert.Contains(vm.Relations, r => r.SourceTable == orders && r.TargetTable == customers);
        Assert.Contains(vm.Relations, r => r.SourceTable == invoices && r.TargetTable == orders);

        // Layer ordering: Customers (0) -> Orders (1) -> Invoices (2)
        Assert.True(customers.X < orders.X);
        Assert.True(orders.X < invoices.X);
    }

    [Fact]
    public void DuplicateTableNamesAcrossSchemas_ResolveExactSchemaTargetAndKeepSeparateCachedPositions()
    {
        var dboUsers = new DiagramTableItem { TableName = "Users", Schema = "dbo", DatabaseType = DatabaseType.MSSQL };
        dboUsers.Columns.Add(new DiagramColumnItem { ColumnName = "Id", DataType = "INT", IsPrimaryKey = true });

        var salesUsers = new DiagramTableItem { TableName = "Users", Schema = "sales", DatabaseType = DatabaseType.MSSQL };
        salesUsers.Columns.Add(new DiagramColumnItem { ColumnName = "Id", DataType = "INT", IsPrimaryKey = true });

        var salesOrders = new DiagramTableItem { TableName = "Orders", Schema = "sales", DatabaseType = DatabaseType.MSSQL };
        salesOrders.Columns.Add(new DiagramColumnItem
        {
            ColumnName = "UserId",
            DataType = "INT",
            IsForeignKey = true,
            ReferencedTable = "sales.Users",
            ReferencedColumn = "Id"
        });

        var key = "dup_schema_pos";
        DiagramCacheService.Instance.Store(key, "Multi", DatabaseType.MSSQL, [dboUsers, salesUsers, salesOrders]);

        var vm = new DatabaseDiagramModalViewModel();
        vm.LoadTables([dboUsers, salesUsers, salesOrders], "Multi", DatabaseType.MSSQL, key);

        var rel = Assert.Single(vm.Relations);
        Assert.Same(salesUsers, rel.TargetTable);

        dboUsers.X = 111;
        salesUsers.X = 777;
        vm.SyncPositionsToCache();

        Assert.True(DiagramCacheService.Instance.TryGet(key, out var cached));
        Assert.Equal(111, cached!.Tables.Single(t => t.FullName == "dbo.Users").X);
        Assert.Equal(777, cached.Tables.Single(t => t.FullName == "sales.Users").X);
    }

    [Fact]
    public void FilterMode_Relations_KeepsReferencedParentTablesSoArrowsStayVisible()
    {
        var vm = new DatabaseDiagramModalViewModel();
        vm.LoadTables(DemoDataProvider.GetSampleDiagramTables(), "Demo", DatabaseType.MSSQL, "demo_rel_filter");

        // Demo has Users -> Roles, Orders -> Users, and isolated Products (no relations)
        vm.SetFilterModeCommand.Execute("Relations");

        Assert.Contains(vm.FilteredTables, t => t.TableName == "Roles");
        Assert.Contains(vm.FilteredTables, t => t.TableName == "Users");
        Assert.Contains(vm.FilteredTables, t => t.TableName == "Orders");
        Assert.DoesNotContain(vm.FilteredTables, t => t.TableName == "Products");
        Assert.Equal(2, vm.Relations.Count);
    }

    [Fact]
    public void TotalRelationsCount_CountsColumnForeignKeysEvenWithoutOutgoingRelations()
    {
        var parent = new DiagramTableItem { TableName = "Categories", Schema = "dbo" };
        parent.Columns.Add(new DiagramColumnItem { ColumnName = "Id", DataType = "INT", IsPrimaryKey = true });

        var child = new DiagramTableItem { TableName = "Items", Schema = "dbo" };
        child.Columns.Add(new DiagramColumnItem
        {
            ColumnName = "CategoryId",
            DataType = "INT",
            IsForeignKey = true,
            ReferencedTable = "Categories",
            ReferencedColumn = "Id"
        });

        var vm = new DatabaseDiagramModalViewModel();
        vm.LoadTables([parent, child], "FkCountDb", DatabaseType.SQLite, "fk_count_db");

        Assert.Single(vm.Relations);
        Assert.Equal(1, vm.TotalRelationsCount);
        Assert.Equal(2, vm.TablesWithRelationsCount);
    }

    [Fact]
    public void LoadTablesAndLoadFromCache_WithNullTables_DoNotCrash()
    {
        var vm = new DatabaseDiagramModalViewModel();

        Assert.Null(Record.Exception(() => vm.LoadTables(null!, "NullDb", DatabaseType.SQLite, "null_db")));
        Assert.Empty(vm.AllTables);

        Assert.Null(Record.Exception(() => vm.LoadFromCache(null!, "NullCache", DatabaseType.SQLite, "null_cache", DateTime.Now)));
        Assert.Empty(vm.AllTables);
    }

    [Fact]
    public void StressLayout_LargeSchemaWithManyTables_ProducesBoundedNonNaNLayout()
    {
        var tables = new List<DiagramTableItem>();
        for (int i = 0; i < 30; i++)
        {
            var t = new DiagramTableItem { TableName = $"Table_{i:D2}", Schema = "dbo" };
            t.Columns.Add(new DiagramColumnItem { ColumnName = "Id", DataType = "INT", IsPrimaryKey = true });
            if (i > 0)
            {
                t.Columns.Add(new DiagramColumnItem
                {
                    ColumnName = "PrevId",
                    DataType = "INT",
                    IsForeignKey = true,
                    ReferencedTable = $"Table_{(i - 1):D2}",
                    ReferencedColumn = "Id"
                });
            }
            if (i > 2)
            {
                t.Columns.Add(new DiagramColumnItem
                {
                    ColumnName = "RootId",
                    DataType = "INT",
                    IsForeignKey = true,
                    ReferencedTable = "Table_00",
                    ReferencedColumn = "Id"
                });
            }
            tables.Add(t);
        }

        var vm = new DatabaseDiagramModalViewModel();
        vm.LoadTables(tables, "LargeDb", DatabaseType.MSSQL, "large_db");

        Assert.Equal(30, vm.TotalTablesCount);
        Assert.True(vm.Relations.Count >= 56);
        Assert.True(vm.AllTables.Select(t => Math.Round(t.X, 1)).Distinct().Count() <= 5);
        Assert.InRange(vm.ZoomLevel, 0.25, 1.25);
        Assert.True(double.IsFinite(vm.PanX) && double.IsFinite(vm.PanY));
        Assert.All(vm.AllTables, t => Assert.True(double.IsFinite(t.X) && double.IsFinite(t.Y)));
        Assert.All(vm.Relations, r =>
        {
            Assert.True(double.IsFinite(r.StartPoint.X) && double.IsFinite(r.StartPoint.Y));
            Assert.True(double.IsFinite(r.EndPoint.X) && double.IsFinite(r.EndPoint.Y));
            Assert.True(double.IsFinite(r.MidX));
        });
    }

    [Fact]
    public void RightToLeftRouting_WhenSourceCardDraggedRightOfTarget_UsesLeftEdgeAnchors()
    {
        var roles = new DiagramTableItem { TableName = "Roles", Schema = "dbo", X = 60, Y = 60, Width = 260, Height = 120 };
        roles.Columns.Add(new DiagramColumnItem { ColumnName = "Id", DataType = "INT", IsPrimaryKey = true });

        var users = new DiagramTableItem { TableName = "Users", Schema = "dbo", X = 500, Y = 60, Width = 260, Height = 120 };
        users.Columns.Add(new DiagramColumnItem { ColumnName = "RoleId", DataType = "INT", IsForeignKey = true, ReferencedTable = "Roles", ReferencedColumn = "Id" });

        var vm = new DatabaseDiagramModalViewModel();
        vm.LoadFromCache([roles, users], "DragDb", DatabaseType.SQLite, "drag_db", DateTime.Now);

        var rel = Assert.Single(vm.Relations);
        Assert.Equal(-1, rel.StartDirection);
        Assert.Equal(-1, rel.EndDirection);
        Assert.Equal(users.X, rel.StartPoint.X);
        Assert.Equal(roles.X + roles.Width, rel.EndPoint.X);
    }

    [Fact]
    public void BuildMermaidDiagram_GeneratesValidEntityNamesWithoutColumnSuffixes()
    {
        var customers = new DiagramTableItem { TableName = "Customers", Schema = "crm" };
        customers.Columns.Add(new DiagramColumnItem { ColumnName = "Id", DataType = "INT", IsPrimaryKey = true });

        var orders = new DiagramTableItem { TableName = "Order Items", Schema = "sales" };
        orders.Columns.Add(new DiagramColumnItem { ColumnName = "Order Id", DataType = "DECIMAL(10,2)", IsPrimaryKey = true });
        orders.Columns.Add(new DiagramColumnItem { ColumnName = "CustomerId", DataType = "INT", IsForeignKey = true, ReferencedTable = "crm.Customers", ReferencedColumn = "Id" });

        var vm = new DatabaseDiagramModalViewModel();
        vm.LoadTables([customers, orders], "MermaidDb", DatabaseType.MSSQL, "mermaid_db");

        var mermaid = vm.BuildMermaidDiagram();

        Assert.Contains("erDiagram", mermaid);
        Assert.Contains("Order_Items {", mermaid);
        Assert.Contains("DECIMAL_10_2_ Order_Id PK", mermaid);
        Assert.Contains("Order_Items }o--|| Customers : references", mermaid);
        Assert.DoesNotContain("Customers.Id", mermaid);
    }
}
