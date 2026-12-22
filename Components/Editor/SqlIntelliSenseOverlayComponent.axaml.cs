using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Quell.Services;
using Quell.Services.DatabaseProviders;

namespace Quell.Components;

public partial class SqlIntelliSenseOverlayComponent : UserControl
{
    private const int MaxVisibleItems = 60;
    private readonly List<SqlCompletionData> _currentMatches = new();
    private readonly HashSet<string> _inFlightSchemaLoads = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _inFlightSessionWarms = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _schemaLoadLock = new();
    private string _activeFilterWord = string.Empty;

    public event EventHandler<SqlCompletionData>? ItemCommitted;
    public event EventHandler? Dismissed;
    public event EventHandler? SchemaLoaded;

    public int ItemCount => _currentMatches.Count;
    public SqlCompletionData? SelectedItem => ItemsListBox.SelectedItem as SqlCompletionData;
    public string ActiveFilterWord => _activeFilterWord;

    public static bool IsTableContext(string? textBeforeWord)
        => SqlIntelliSenseContext.IsTableContext(textBeforeWord);

    public SqlIntelliSenseOverlayComponent()
    {
        InitializeComponent();

        ItemsListBox.SelectionChanged += OnSelectionChanged;
        ItemsListBox.DoubleTapped += (s, e) => CommitSelected();
        ItemsListBox.PointerPressed += OnListBoxPointerPressed;
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        DatabaseSessionService.Instance.TablesCached += OnExternalMetadataLoaded;
        DatabaseMetadataService.Instance.IntelliSenseColumnsLoaded += OnExternalMetadataLoaded;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        DatabaseSessionService.Instance.TablesCached -= OnExternalMetadataLoaded;
        DatabaseMetadataService.Instance.IntelliSenseColumnsLoaded -= OnExternalMetadataLoaded;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnExternalMetadataLoaded(string sessionKey)
    {
        if (string.IsNullOrEmpty(sessionKey)) return;
        string? activeKey = DatabaseSessionService.Instance.ActiveSession?.Key;
        if (!string.IsNullOrEmpty(activeKey) && !activeKey.Equals(sessionKey, StringComparison.OrdinalIgnoreCase))
        {
            return;
        }

        Dispatcher.UIThread.Post(() => SchemaLoaded?.Invoke(this, EventArgs.Empty));
    }

    private static double GetKeywordPriority(string kw, string query)
        => SqlIntelliSenseContext.GetKeywordPriority(kw, query);

    private static double GetSnippetPriority(string snipKeyword, string query)
        => SqlIntelliSenseContext.GetSnippetPriority(snipKeyword, query);

    public IReadOnlyList<TableMetadata> GetCurrentActiveTables()
    {
        var sessionService = DatabaseSessionService.Instance;
        if (!sessionService.IsConnected) return Array.Empty<TableMetadata>();

        string? activeSessionKey = sessionService.ActiveSession?.Key;
        var sessionTables = sessionService.GetActiveCachedTables();
        if (sessionTables.Count > 0) return sessionTables;

        var metaTables = DatabaseMetadataService.Instance.TryGetCachedTables(activeSessionKey);
        if (metaTables.Count > 0) return metaTables;

        return SqlKeywordsService.Instance.ActiveTables;
    }

    public void PreloadTableSchema(string? tableName)
    {
        if (string.IsNullOrWhiteSpace(tableName)) return;
        var sessionService = DatabaseSessionService.Instance;
        if (!sessionService.IsConnected) return;

        string? activeSessionKey = sessionService.ActiveSession?.Key;
        if (DatabaseMetadataService.Instance.TryGetCachedIntelliSenseSchema(tableName, activeSessionKey) != null)
        {
            return;
        }

        TriggerBackgroundSchemaLoad(new List<string> { tableName }, activeSessionKey);
    }

    public bool UpdateFilter(string currentWord, bool showAll = false, string? textBefore = null, string? fullText = null, int caretOffset = -1)
    {
        try
        {
            var keywordsService = SqlKeywordsService.Instance;
            var sessionService = DatabaseSessionService.Instance;
            string? activeSessionKey = sessionService.ActiveSession?.Key;
            var activeTables = GetCurrentActiveTables();
            var activeRoutines = sessionService.IsConnected
                ? sessionService.GetActiveCachedRoutines()
                : Array.Empty<TableMetadata>();
            string activeDbName = !string.IsNullOrWhiteSpace(keywordsService.ActiveDatabaseName)
                ? keywordsService.ActiveDatabaseName
                : (sessionService.ActiveConfig?.Database ?? string.Empty);

            if (sessionService.IsConnected && !string.IsNullOrEmpty(activeSessionKey))
            {
                if (activeTables.Count == 0 || !DatabaseMetadataService.Instance.HasPreloadedIntelliSenseColumns(activeSessionKey))
                {
                    TriggerBackgroundSessionWarm(activeSessionKey);
                }
            }

            var suggestionResult = SqlIntelliSenseContext.BuildSuggestions(
                currentWord: currentWord,
                showAll: showAll,
                textBefore: textBefore,
                fullText: fullText,
                caretOffset: caretOffset,
                activeTables: activeTables,
                activeDatabaseName: activeDbName,
                keywords: keywordsService.Keywords,
                snippets: keywordsService.Snippets,
                cachedSchemaLookup: tblName => DatabaseMetadataService.Instance.TryGetCachedIntelliSenseSchema(tblName, activeSessionKey),
                isConnected: sessionService.IsConnected,
                allowDemoFallback: !sessionService.IsConnected,
                activeRoutines: activeRoutines);

            if (sessionService.IsConnected && suggestionResult.MissingTablesToLoad.Count > 0)
            {
                TriggerBackgroundSchemaLoad(suggestionResult.MissingTablesToLoad, activeSessionKey);
            }

            _currentMatches.Clear();
            _currentMatches.AddRange(suggestionResult.Items);

            if (_currentMatches.Count == 0)
            {
                Hide();
                return false;
            }

            _activeFilterWord = currentWord ?? string.Empty;
            ItemsListBox.ItemsSource = null;
            ItemsListBox.ItemsSource = _currentMatches.Take(MaxVisibleItems).ToList();
            ItemsListBox.SelectedIndex = 0;

            IsVisible = true;
            return true;
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[SqlIntelliSenseOverlay.UpdateFilter Exception]: {ex}");
            Hide();
            return false;
        }
    }

    private void TriggerBackgroundSessionWarm(string sessionKey)
    {
        lock (_schemaLoadLock)
        {
            if (!_inFlightSessionWarms.Add(sessionKey))
            {
                return;
            }
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await DatabaseMetadataService.Instance
                    .WarmSessionForIntelliSenseAsync(sessionKey)
                    .ConfigureAwait(false);
            }
            catch
            {
            }
            finally
            {
                lock (_schemaLoadLock)
                {
                    _inFlightSessionWarms.Remove(sessionKey);
                }
            }
        });
    }

    private void TriggerBackgroundSchemaLoad(List<string> missingTables, string? sessionKey)
    {
        var toLoad = new List<string>();
        lock (_schemaLoadLock)
        {
            foreach (var tbl in missingTables)
            {
                string key = $"{sessionKey ?? string.Empty}|{tbl}";
                if (_inFlightSchemaLoads.Add(key))
                {
                    toLoad.Add(tbl);
                }
            }
        }

        if (toLoad.Count == 0) return;

        _ = Task.Run(async () =>
        {
            bool anyLoaded = false;
            foreach (var tbl in toLoad)
            {
                string key = $"{sessionKey ?? string.Empty}|{tbl}";
                try
                {
                    var detail = await DatabaseMetadataService.Instance
                        .GetTableSchemaAsync(tbl, sessionKey)
                        .ConfigureAwait(false);
                    if (detail != null && detail.Columns.Count > 0)
                    {
                        anyLoaded = true;
                    }
                }
                catch
                {
                }
                finally
                {
                    lock (_schemaLoadLock)
                    {
                        _inFlightSchemaLoads.Remove(key);
                    }
                }
            }

            if (anyLoaded)
            {
                Dispatcher.UIThread.Post(() => SchemaLoaded?.Invoke(this, EventArgs.Empty));
            }
        });
    }

    public void PositionAt(Point canvasPoint, double lineHeight, Size canvasSize)
    {
        try
        {
            double boxWidth = CardContainer.Width > 0 ? CardContainer.Width : 340.0;
            double boxHeight = 260.0;
            double canvasW = canvasSize.Width;
            double canvasH = canvasSize.Height;

            // Compute Left
            double left = canvasPoint.X;
            if (canvasW > 0 && left + boxWidth > canvasW)
            {
                left = Math.Max(6, canvasW - boxWidth - 12);
            }
            left = Math.Max(6, left);

            // Compute Top (flip above caret if near bottom)
            double top = canvasPoint.Y + 2;
            if (canvasH > 0 && top + boxHeight > canvasH && canvasPoint.Y > (boxHeight + 25))
            {
                double lh = lineHeight > 0 ? lineHeight : 18.0;
                top = Math.Max(6, canvasPoint.Y - boxHeight - lh - 4);
            }
            top = Math.Max(6, top);

            Canvas.SetLeft(this, left);
            Canvas.SetTop(this, top);
        }
        catch
        {
        }
    }

    public void SelectNext()
    {
        int visibleCount = Math.Min(MaxVisibleItems, _currentMatches.Count);
        if (visibleCount == 0) return;
        int nextIndex = Math.Min(visibleCount - 1, ItemsListBox.SelectedIndex + 1);
        ItemsListBox.SelectedIndex = nextIndex;
        if (ItemsListBox.SelectedItem != null)
        {
            ItemsListBox.ScrollIntoView(ItemsListBox.SelectedItem);
        }
    }

    public void SelectPrevious()
    {
        if (_currentMatches.Count == 0) return;
        int prevIndex = Math.Max(0, ItemsListBox.SelectedIndex - 1);
        ItemsListBox.SelectedIndex = prevIndex;
        if (ItemsListBox.SelectedItem != null)
        {
            ItemsListBox.ScrollIntoView(ItemsListBox.SelectedItem);
        }
    }

    public void CommitSelected()
    {
        if (SelectedItem != null)
        {
            var item = SelectedItem;
            Hide();
            ItemCommitted?.Invoke(this, item);
        }
        else
        {
            Hide();
        }
    }

    public void Hide()
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => Hide());
            return;
        }

        IsVisible = false;
        _currentMatches.Clear();
        _activeFilterWord = string.Empty;
        Dismissed?.Invoke(this, EventArgs.Empty);
    }

    private void OnSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (SelectedItem != null && !string.IsNullOrWhiteSpace(SelectedItem.Description?.ToString()))
        {
            DescriptionText.Text = SelectedItem.Description.ToString();
            DescriptionBorder.IsVisible = true;
        }
        else
        {
            DescriptionBorder.IsVisible = false;
        }
    }

    private void OnListBoxPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        // Ignore clicks on the scrollbar so users can scroll long table/column lists
        if (e.Source is Visual v && v.FindAncestorOfType<ScrollBar>(includeSelf: true) != null)
        {
            return;
        }

        Dispatcher.UIThread.Post(() =>
        {
            if (SelectedItem != null)
            {
                CommitSelected();
            }
        }, DispatcherPriority.Input);
    }
}
