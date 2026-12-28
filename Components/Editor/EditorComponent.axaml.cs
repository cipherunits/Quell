using System;
using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using AvaloniaEdit.Document;
using AvaloniaEdit.Rendering;
using System.Threading.Tasks;
using Quell.Services;
using Quell.ViewModels;

namespace Quell.Components;

public partial class EditorComponent : UserControl
{
    private EditorViewModel? _viewModel;
    private bool _lastShowAll;

    public EditorComponent()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;

        // 1. Install SQL Keyword Syntax Colorizer (Dynamic Highlighting)
        CodeEditor.TextArea.TextView.LineTransformers.Add(new SqlKeywordColorizer());
        ThemeService.Instance.KeywordColorChanged += (s, e) => CodeEditor.TextArea?.TextView?.Redraw();
        ThemeService.Instance.ThemeChanged += (s, e) => CodeEditor.TextArea?.TextView?.Redraw();
        ThemeService.Instance.PanelCustomizationChanged += OnPanelCustomizationChanged;

        // 2. Install Code Completion & Keyboard Handlers
        CodeEditor.TextArea.TextEntered += OnTextEntered;
        CodeEditor.TextArea.KeyDown += OnKeyDown;
        CodeEditor.TextArea.PointerPressed += (s, e) => HideCompletion();
        CodeEditor.PointerWheelChanged += OnPointerWheelChanged;
        if (IntelliSenseOverlay != null)
        {
            IntelliSenseOverlay.SchemaLoaded += OnIntelliSenseSchemaLoaded;
        }

        // 3. Selection Tracking: synchronizes mouse/keyboard text selections and text edits
        CodeEditor.TextArea.SelectionChanged += OnSelectionChanged;
        CodeEditor.TextChanged += OnEditorTextChanged;

        // Tunneling key handler ensures zoom shortcuts & completion navigation are intercepted
        AddHandler(KeyDownEvent, OnTunnelKeyDown, RoutingStrategies.Tunnel);
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_viewModel != null)
        {
            _viewModel.PropertyChanged -= OnViewModelPropertyChanged;
            if (_viewModel.GetActiveSelection != null)
            {
                _viewModel.GetActiveSelection = null;
            }
        }

        _viewModel = DataContext as EditorViewModel;

        if (_viewModel != null)
        {
            _viewModel.PropertyChanged += OnViewModelPropertyChanged;
            _viewModel.GetActiveSelection = () => CodeEditor?.SelectedText ?? string.Empty;
            LoadActiveTabContent();
        }
    }

    private void OnSelectionChanged(object? sender, EventArgs e)
    {
        if (_viewModel?.SelectedTab != null && CodeEditor != null)
        {
            _viewModel.SelectedTab.SelectedText = CodeEditor.SelectedText ?? string.Empty;
        }
    }

    private void OnEditorTextChanged(object? sender, EventArgs e)
    {
        if (_viewModel?.SelectedTab != null && CodeEditor != null)
        {
            _viewModel.SelectedTab.SelectedText = CodeEditor.SelectedText ?? string.Empty;
        }
    }

    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(EditorViewModel.SelectedTab))
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                HideCompletion();
                LoadActiveTabContent();
            }
            else
            {
                Dispatcher.UIThread.Post(() =>
                {
                    HideCompletion();
                    LoadActiveTabContent();
                });
            }
        }
    }

    private void LoadActiveTabContent()
    {
        if (_viewModel?.SelectedTab == null || CodeEditor == null) return;

        if (CodeEditor.Document != _viewModel.SelectedTab.Document)
        {
            CodeEditor.Document = _viewModel.SelectedTab.Document;
            CodeEditor.TextArea.Focus();
        }

        // Keep selection state in sync
        _viewModel.SelectedTab.SelectedText = CodeEditor.SelectedText ?? string.Empty;
    }

    private void OnPanelCustomizationChanged(object? sender, PanelCustomizationRecord custom)
    {
        if (CodeEditor != null)
        {
            if (custom.EditorFontSize >= 8.0)
            {
                CodeEditor.FontSize = custom.EditorFontSize;
            }
            CodeEditor.ShowLineNumbers = custom.EditorShowLineNumbers;
            CodeEditor.TextArea?.TextView?.Redraw();
        }
    }

    private void OnTabStripTabSelected(object? sender, EditorTabItem tab)
    {
        HideCompletion();
    }

    public void OnTabPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        HideCompletion();
        if ((sender as Border)?.DataContext is EditorTabItem clickedTab && _viewModel != null)
        {
            _viewModel.SelectTab(clickedTab);
        }
    }

    #region Zoom Implementation (Ctrl + Plus / Minus / 0)

    public void ZoomIn()
    {
        if (CodeEditor != null)
        {
            CodeEditor.FontSize = Math.Min(40.0, Math.Round(CodeEditor.FontSize + 1.0));
            if (IntelliSenseOverlay?.IsVisible == true) PositionIntelliSense();
        }
    }

    public void ZoomOut()
    {
        if (CodeEditor != null)
        {
            CodeEditor.FontSize = Math.Max(8.0, Math.Round(CodeEditor.FontSize - 1.0));
            if (IntelliSenseOverlay?.IsVisible == true) PositionIntelliSense();
        }
    }

    public void ResetZoom()
    {
        if (CodeEditor != null)
        {
            CodeEditor.FontSize = 13.0;
            if (IntelliSenseOverlay?.IsVisible == true) PositionIntelliSense();
        }
    }

    private void OnPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (e.Delta.Y > 0)
            {
                ZoomIn();
                e.Handled = true;
            }
            else if (e.Delta.Y < 0)
            {
                ZoomOut();
                e.Handled = true;
            }
        }
    }

    public void OnRunInTerminalClicked(object? sender, RoutedEventArgs e)
    {
        var textToSend = !string.IsNullOrWhiteSpace(CodeEditor.SelectedText)
            ? CodeEditor.SelectedText
            : CodeEditor.Text;

        if (string.IsNullOrWhiteSpace(textToSend)) return;

        var mainVm = (VisualRoot as Window)?.DataContext as MainViewModel;
        mainVm?.RunSelectionInTerminalCommand.Execute(textToSend);
    }

    public async void OnCopyClicked(object? sender, RoutedEventArgs e)
    {
        await CopySelectionAsync();
    }

    public async Task<bool> CopySelectionAsync()
    {
        try
        {
            if (CodeEditor?.Document == null) return false;

            string text = CodeEditor.SelectedText ?? string.Empty;
            if (string.IsNullOrEmpty(text) && CodeEditor.Options.CutCopyWholeLine && CodeEditor.Document.LineCount > 0)
            {
                int lineNum = Math.Clamp(CodeEditor.TextArea.Caret.Line, 1, CodeEditor.Document.LineCount);
                var line = CodeEditor.Document.GetLineByNumber(lineNum);
                text = CodeEditor.Document.GetText(line.Offset, line.TotalLength);
            }

            if (string.IsNullOrEmpty(text)) return false;

            text = TextUtilities.NormalizeNewLines(text, Environment.NewLine);
            return await ClipboardService.CopyTextAsync(text, CodeEditor);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EditorComponent.CopySelectionAsync Exception]: {ex.Message}");
            return false;
        }
    }

    public void CutSelection() => CodeEditor?.Cut();
    public void PasteClipboard() => CodeEditor?.Paste();
    public void UndoEdit()
    {
        if (CodeEditor?.CanUndo == true)
        {
            HideCompletion();
            CodeEditor.Undo();
        }
    }
    public void RedoEdit()
    {
        if (CodeEditor?.CanRedo == true)
        {
            HideCompletion();
            CodeEditor.Redo();
        }
    }

    private bool HandleClipboardKeys(KeyEventArgs e)
    {
        if (CodeEditor == null) return false;

        bool editorFocused = CodeEditor.IsKeyboardFocusWithin || CodeEditor.TextArea.IsKeyboardFocusWithin;
        if (!editorFocused) return false;

        bool isPrimaryMod = e.KeyModifiers is KeyModifiers.Control or KeyModifiers.Meta;
        if (!isPrimaryMod) return false;

        // Always handle Copy via resilient ClipboardService and PhysicalKey (supports non-Latin layouts like Persian)
        if (e.Key == Key.C || e.PhysicalKey == PhysicalKey.C || (e.Key == Key.Insert && e.KeyModifiers == KeyModifiers.Control))
        {
            _ = CopySelectionAsync();
            e.Handled = true;
            return true;
        }

        // Fallback for non-Latin layouts (Key.None) or when focus lands on TextEditor wrapper rather than TextArea
        bool needsFallback = e.Key == Key.None || !CodeEditor.TextArea.IsKeyboardFocusWithin;
        if (!needsFallback) return false;

        if (e.PhysicalKey == PhysicalKey.X)
        {
            CodeEditor.Cut();
            e.Handled = true;
            return true;
        }

        if (e.PhysicalKey == PhysicalKey.V)
        {
            CodeEditor.Paste();
            e.Handled = true;
            return true;
        }

        if (e.PhysicalKey == PhysicalKey.A)
        {
            CodeEditor.SelectAll();
            e.Handled = true;
            return true;
        }

        if (e.PhysicalKey == PhysicalKey.Z)
        {
            UndoEdit();
            e.Handled = true;
            return true;
        }

        if (e.PhysicalKey == PhysicalKey.Y)
        {
            RedoEdit();
            e.Handled = true;
            return true;
        }

        return false;
    }

    private void OnTunnelKeyDown(object? sender, KeyEventArgs e)
    {
        // 0. Run in Terminal shortcut (Ctrl+Shift+Enter)
        if (e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift) && e.Key == Key.Enter)
        {
            e.Handled = true;
            OnRunInTerminalClicked(this, new RoutedEventArgs());
            return;
        }

        // 0b. Resilient Copy / Clipboard handling (supports non-Latin keyboard layouts & wrapper focus)
        if (HandleClipboardKeys(e)) return;

        // 1. First priority: Handle Zoom shortcuts (Ctrl++, Ctrl+-, Ctrl+0)
        if (HandleZoomKeys(e)) return;

        // 1b. Ctrl+Space manual IntelliSense trigger (handled in tunnel so TextArea & non-Latin layouts don't swallow it)
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control) &&
            (e.Key == Key.Space || e.PhysicalKey == PhysicalKey.Space))
        {
            if (CodeEditor?.Document != null)
            {
                int caretOffset = CodeEditor.CaretOffset;
                string currentWord = GetWordBeforeOffset(caretOffset);
                int startOffset = Math.Max(0, caretOffset - currentWord.Length);
                string textBefore = CodeEditor.Document.GetText(0, startOffset);
                ShowIntelliSense(currentWord, showAll: true, textBefore: textBefore);
                e.Handled = true;
                return;
            }
        }

        // 2. Second priority: If IntelliSense overlay is visible, intercept navigation and commit keys
        if (IntelliSenseOverlay?.IsVisible == true)
        {
            if (e.Key == Key.Escape)
            {
                HideCompletion();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Down)
            {
                IntelliSenseOverlay.SelectNext();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Up)
            {
                IntelliSenseOverlay.SelectPrevious();
                e.Handled = true;
                return;
            }

            if (e.Key is Key.Tab or Key.Enter)
            {
                IntelliSenseOverlay.CommitSelected();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Back)
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (CodeEditor?.Document == null || IntelliSenseOverlay == null) return;
                    int caretOffset = CodeEditor.CaretOffset;
                    string currentWord = GetWordBeforeOffset(caretOffset);
                    int startOffset = Math.Max(0, caretOffset - currentWord.Length);
                    string textBefore = CodeEditor.Document.GetText(0, startOffset);
                    bool hasTables = IntelliSenseOverlay.GetCurrentActiveTables().Count > 0 ||
                                     Services.DatabaseProviders.DatabaseSessionService.Instance.IsConnected;
                    if (currentWord.Length >= 1 ||
                        SqlIntelliSenseContext.ShouldKeepOpenOnEmptyWord(textBefore, CodeEditor.Document.Text, caretOffset, hasTables))
                    {
                        ShowIntelliSense(currentWord, showAll: false, textBefore: textBefore);
                    }
                    else
                    {
                        HideCompletion();
                    }
                }, DispatcherPriority.Input);
                return;
            }
        }
    }

    private bool HandleZoomKeys(KeyEventArgs e)
    {
        bool isCtrl = e.KeyModifiers.HasFlag(KeyModifiers.Control);
        if (!isCtrl) return false;

        // Zoom In: Ctrl + Plus, Ctrl + Add, Ctrl + '=' (OemPlus)
        if (e.Key is Key.OemPlus or Key.Add)
        {
            ZoomIn();
            e.Handled = true;
            return true;
        }

        // Zoom Out: Ctrl + Minus, Ctrl + Subtract, Ctrl + '-' (OemMinus)
        if (e.Key is Key.OemMinus or Key.Subtract)
        {
            ZoomOut();
            e.Handled = true;
            return true;
        }

        // Reset Zoom: Ctrl + 0 or Ctrl + NumPad0
        if (e.Key is Key.D0 or Key.NumPad0)
        {
            ResetZoom();
            e.Handled = true;
            return true;
        }

        return false;
    }

    #endregion

    #region IntelliSense Integration

    private void OnTextEntered(object? sender, TextInputEventArgs e)
    {
        try
        {
            if (string.IsNullOrEmpty(e.Text)) return;

            char enteredChar = e.Text[0];

            // Trigger or update completion when typing alphanumeric, underscore, dot, or context delimiters
            if (char.IsLetterOrDigit(enteredChar) || enteredChar == '_')
            {
                int caretOffset = CodeEditor.CaretOffset;
                string currentWord = GetWordBeforeOffset(caretOffset);

                if (currentWord.Length >= 1)
                {
                    int startOffset = Math.Max(0, caretOffset - currentWord.Length);
                    string textBefore = CodeEditor.Document.GetText(0, startOffset);
                    ShowIntelliSense(currentWord, showAll: false, textBefore: textBefore);
                }
                else
                {
                    HideCompletion();
                }
            }
            else if (enteredChar is '.' or ' ' or '[' or '"' or '`' or ',' or '(')
            {
                int caretOffset = CodeEditor.CaretOffset;
                string textBefore = CodeEditor.Document.GetText(0, caretOffset);
                string fullText = CodeEditor.Document.Text;

                if (enteredChar == ' ')
                {
                    string? completedTable = SqlIntelliSenseContext.ExtractJustCompletedTableName(textBefore);
                    if (!string.IsNullOrWhiteSpace(completedTable))
                    {
                        IntelliSenseOverlay?.PreloadTableSchema(completedTable);
                    }
                }

                bool hasTables = (IntelliSenseOverlay?.GetCurrentActiveTables().Count ?? 0) > 0 ||
                                 Services.DatabaseProviders.DatabaseSessionService.Instance.IsConnected;
                if (SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter(enteredChar, textBefore, fullText, caretOffset, hasTables))
                {
                    ShowIntelliSense(string.Empty, showAll: false, textBefore: textBefore);
                }
                else
                {
                    HideCompletion();
                }
            }
            else
            {
                // Typing newlines, semicolons, or other punctuation closes the suggestion box
                HideCompletion();
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[EditorComponent.OnTextEntered Exception]: {ex}");
        }
    }

    private void OnKeyDown(object? sender, KeyEventArgs e)
    {
        try
        {
            // 0. Handle Zoom Shortcuts
            if (HandleZoomKeys(e)) return;

            // 1. Explicit Ctrl+Z Undo
            if (e.Key == Key.Z && e.KeyModifiers == KeyModifiers.Control)
            {
                HideCompletion();
                if (CodeEditor.CanUndo)
                {
                    CodeEditor.Undo();
                    e.Handled = true;
                    return;
                }
            }

            // 2. Explicit Ctrl+Y or Ctrl+Shift+Z Redo
            if ((e.Key == Key.Y && e.KeyModifiers == KeyModifiers.Control) ||
                (e.Key == Key.Z && e.KeyModifiers == (KeyModifiers.Control | KeyModifiers.Shift)))
            {
                HideCompletion();
                if (CodeEditor.CanRedo)
                {
                    CodeEditor.Redo();
                    e.Handled = true;
                    return;
                }
            }
        }
        catch
        {
            // Safety guard: key handling must never crash the editor
        }
    }

    private void OnIntelliSenseSchemaLoaded(object? sender, EventArgs e)
    {
        try
        {
            if (CodeEditor?.Document == null || IntelliSenseOverlay == null) return;
            bool editorHasFocus = CodeEditor.TextArea.IsFocused || CodeEditor.IsKeyboardFocusWithin;
            if (!editorHasFocus && !IntelliSenseOverlay.IsVisible) return;

            int caretOffset = CodeEditor.CaretOffset;
            string currentWord = GetWordBeforeOffset(caretOffset);
            int startOffset = Math.Max(0, caretOffset - currentWord.Length);
            string textBefore = CodeEditor.Document.GetText(0, startOffset);
            bool hasTables = IntelliSenseOverlay.GetCurrentActiveTables().Count > 0 ||
                             Services.DatabaseProviders.DatabaseSessionService.Instance.IsConnected;

            if (currentWord.Length >= 1 ||
                _lastShowAll ||
                IntelliSenseOverlay.IsVisible ||
                SqlIntelliSenseContext.ShouldKeepOpenOnEmptyWord(textBefore, CodeEditor.Document.Text, caretOffset, hasTables))
            {
                ShowIntelliSense(currentWord, showAll: _lastShowAll, textBefore: textBefore);
            }
        }
        catch
        {
        }
    }

    public void ShowIntelliSense(string currentWord, bool showAll = false, string? textBefore = null)
    {
        if (IntelliSenseOverlay == null || CodeEditor?.Document == null) return;

        _lastShowAll = showAll;
        int caretOffset = CodeEditor.CaretOffset;
        if (textBefore == null)
        {
            int startOffset = Math.Max(0, caretOffset - currentWord.Length);
            textBefore = CodeEditor.Document.GetText(0, startOffset);
        }

        string fullText = CodeEditor.Document.Text;
        bool hasMatches = IntelliSenseOverlay.UpdateFilter(currentWord, showAll, textBefore, fullText, caretOffset);
        if (hasMatches)
        {
            PositionIntelliSense();
        }
    }

    public void PositionIntelliSense()
    {
        try
        {
            if (CompletionOverlayCanvas == null || IntelliSenseOverlay == null || CodeEditor == null) return;

            Point visualPos;
            try
            {
                visualPos = CodeEditor.TextArea.TextView.GetVisualPosition(CodeEditor.TextArea.Caret.Position, VisualYPosition.LineBottom);
            }
            catch
            {
                var loc = CodeEditor.Document.GetLocation(CodeEditor.CaretOffset);
                double lh = CodeEditor.FontSize * 1.5;
                visualPos = new Point(45 + Math.Max(0, loc.Column - 1) * (CodeEditor.FontSize * 0.65), loc.Line * lh);
            }

            Point canvasPoint = visualPos;
            if (CodeEditor.TextArea.TextView != null)
            {
                var relative = CodeEditor.TextArea.TextView.TranslatePoint(visualPos, CompletionOverlayCanvas);
                if (relative.HasValue)
                {
                    canvasPoint = relative.Value;
                }
            }

            double lineHeight = (CodeEditor.TextArea.TextView?.DefaultLineHeight ?? 0) > 0
                ? CodeEditor.TextArea.TextView!.DefaultLineHeight
                : (CodeEditor.FontSize * 1.5);

            IntelliSenseOverlay.PositionAt(canvasPoint, lineHeight, CompletionOverlayCanvas.Bounds.Size);
        }
        catch
        {
        }
    }

    public void OnIntelliSenseItemCommitted(object? sender, SqlCompletionData selectedItem)
    {
        try
        {
            if (CodeEditor?.Document == null || selectedItem == null) return;

            int caretOffset = CodeEditor.CaretOffset;
            string currentWord = GetWordBeforeOffset(caretOffset);
            int startOffset = Math.Max(0, caretOffset - currentWord.Length);

            // Keywords/columns/tables close matching quotes and get a trailing space when not followed by delimiter
            char? prevChar = startOffset > 0
                ? CodeEditor.Document.GetCharAt(startOffset - 1)
                : null;
            char? nextChar = caretOffset < CodeEditor.Document.TextLength
                ? CodeEditor.Document.GetCharAt(caretOffset)
                : null;
            string textToInsert = SqlIntelliSenseContext.ComputeCommitInsertionText(selectedItem, nextChar, prevChar);

            CodeEditor.Document.Replace(startOffset, currentWord.Length, textToInsert);
            CodeEditor.CaretOffset = startOffset + textToInsert.Length;
            _lastShowAll = false;

            CodeEditor.TextArea.Focus();

            // Warm column schema immediately when user selects a database table
            if (selectedItem.IsTable && !string.Equals(selectedItem.Category, "Alias", StringComparison.OrdinalIgnoreCase))
            {
                IntelliSenseOverlay?.PreloadTableSchema(selectedItem.InsertionText);
            }

            // Chain-trigger tables/columns right after committing clauses like FROM, JOIN, WHERE, SELECT * FROM
            if ((selectedItem.IsKeyword || selectedItem.IsSnippet) && textToInsert.EndsWith(' '))
            {
                int newCaret = CodeEditor.CaretOffset;
                string newTextBefore = CodeEditor.Document.GetText(0, newCaret);
                string newFullText = CodeEditor.Document.Text;
                bool hasTables = (IntelliSenseOverlay?.GetCurrentActiveTables().Count ?? 0) > 0 ||
                                 Services.DatabaseProviders.DatabaseSessionService.Instance.IsConnected;

                if (SqlIntelliSenseContext.ShouldAutoTriggerOnDelimiter(' ', newTextBefore, newFullText, newCaret, hasTables))
                {
                    Dispatcher.UIThread.Post(() => ShowIntelliSense(string.Empty, showAll: false, textBefore: newTextBefore));
                }
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[OnIntelliSenseItemCommitted Exception]: {ex}");
        }
    }

    public void UpdateAndShowCompletion(string currentWord, bool showAll = false)
    {
        ShowIntelliSense(currentWord, showAll);
    }

    public void CommitSelectedCompletion()
    {
        IntelliSenseOverlay?.CommitSelected();
    }

    public void HideCompletion()
    {
        _lastShowAll = false;
        IntelliSenseOverlay?.Hide();
    }

    public string GetWordBeforeOffset(int offset)
    {
        if (CodeEditor?.Document == null || offset <= 0) return string.Empty;

        int maxOffset = Math.Min(offset, CodeEditor.Document.TextLength);
        int start = maxOffset;
        while (start > 0)
        {
            char c = CodeEditor.Document.GetCharAt(start - 1);
            if (!char.IsLetterOrDigit(c) && c != '_')
            {
                break;
            }
            start--;
        }

        return CodeEditor.Document.GetText(start, maxOffset - start);
    }

    #endregion
}
