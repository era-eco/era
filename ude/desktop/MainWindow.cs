using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Era.Ude.Core;
using Microsoft.Win32;

namespace Era.Ude.Desktop
{
    public enum SidebarPanelKind
    {
        Explorer = 0,
        Outline = 1,
        Edk = 2,
        Templates = 3
    }

    /// <summary>
    /// ERA UDE desktop shell.
    ///
    /// Layout (top to bottom):
    ///   1. Header (44px): logo + menu bar | search box (Ctrl+P) | Check, Build, Run, theme toggle
    ///   2. Workspace: icon rail | sidebar (Files, Outline, EDK, Templates) | tabs + breadcrumb + editor
    ///                 + collapsible bottom panel (Output, Problems, Bytecode, EDK modules)
    ///   3. Status bar (24px): problems indicator + last action | cursor position + theme
    /// Overlays: quick search (Ctrl+P) and keyboard shortcuts (F1).
    /// </summary>
    public sealed class EraIdeWindow : Window
    {
        private enum StatusBadgeKind
        {
            Ready = 0,
            Pass = 1,
            ReaderMode = 2,
            Error = 3
        }

        private sealed class OpenEditorTab
        {
            public string Key;
            public string FilePath;
            public string Title;
            public string Content;
            public bool IsDirty;
            public bool IsReadOnly;
            public int CaretIndex;
        }

        private sealed class EdkModuleRowInfo
        {
            public string ModuleName;
            public string Version;
            public string FilesSummary;
            public WorkspaceEntry Entry;
        }

        private enum QuickItemKind
        {
            WorkspaceFile = 0,
            EdkFile = 1,
            Template = 2,
            Command = 3
        }

        private sealed class QuickSwitchEntry
        {
            public QuickItemKind Kind;
            public string Category;
            public string Title;
            public string Detail;
            public string TargetPath;
            public string TemplateId;
            public string CommandId;
            public bool IsReadOnly;
            public string DisplayLabel;
        }

        private const string EdkVersion = "0.3.0";
        private const string CodeFont = "Consolas";
        private const string IconFont = "Segoe Fluent Icons, Segoe MDL2 Assets";

        private const string GlyphFiles = "\uE8B7";
        private const string GlyphOutline = "\uE8FD";
        private const string GlyphLibrary = "\uE8F1";
        private const string GlyphTemplates = "\uE8A5";
        private const string GlyphPanel = "\uE756";
        private const string GlyphKeyboard = "\uE765";
        private const string GlyphSearch = "\uE721";
        private const string GlyphPlay = "\uE768";
        private const string GlyphBuild = "\uE90F";
        private const string GlyphCheck = "\uE73E";
        private const string GlyphSun = "\uE706";
        private const string GlyphMoon = "\uE708";
        private const string GlyphRefresh = "\uE72C";
        private const string GlyphOpenFolder = "\uE838";
        private const string GlyphCollapse = "\uE76B";
        private const string GlyphClose = "\uE8BB";
        private const string GlyphUp = "\uE70E";
        private const string GlyphDown = "\uE70D";
        private const string GlyphLock = "\uE72E";
        private const string GlyphError = "\uEA39";
        private const string GlyphClear = "\uE74D";

        private string _workspaceRoot;
        private string _currentFilePath;
        private bool _isDirty;
        private bool _isReadOnlyFile;
        private bool _suppressTextEvents;
        private bool _suppressFindEvents;
        private bool _suppressQuickEvents;

        private UiColorMode _colorMode;
        private SyntaxThemeKind _syntaxTheme;
        private double _editorFontSize;
        private bool _wordWrapEnabled;
        private int _lastCursorLine;
        private int _lastCursorCol;
        private int _untitledCounter;
        private int _lastDiagnosticCount;
        private string _activeSymbolName;
        private string _breadcrumbPlainText;

        private bool _isSidebarOpen;
        private SidebarPanelKind _activeSidebarPanel;
        private double _sidebarWidth;
        private bool _isDockOpen;
        private double _dockHeight;
        private bool _isFindBarOpen;
        private bool _isQuickSwitcherOpen;
        private bool _isShortcutsOpen;

        private StatusBadgeKind _badgeKind;
        private string _badgeLabel;

        private readonly List<OpenEditorTab> _openTabs;
        private OpenEditorTab _activeTab;
        private readonly List<EdkModuleRowInfo> _discoveredEdkModules;
        private readonly List<string> _recentFiles;

        private readonly List<Button> _ghostButtons;
        private readonly List<Button> _iconButtons;
        private readonly List<TextBlock> _edkHeaderTexts;
        private readonly List<MenuItem> _syntaxThemeMenuItems;

        private Style _ghostStyle;
        private Style _listItemStyle;
        private readonly Style _overlayEditorStyle;
        private readonly Style _dockTabItemStyle;

        // 1. Header
        private readonly Border _topBar;
        private readonly TextBlock _brandTitle;
        private readonly Button _projectWidgetBtn = new Button();
        private readonly Border _projectBadge = new Border();
        private readonly TextBlock _projectBadgeText = new TextBlock();
        private readonly TextBlock _projectNameText = new TextBlock();
        private readonly TextBlock _projectChevron = new TextBlock();
        private readonly Menu _menuBar;
        private readonly MenuItem _fileMenuItem;
        private readonly MenuItem _newFromTemplateMenuItem;
        private readonly MenuItem _recentFilesMenuItem;
        private readonly MenuItem _editMenuItem;
        private readonly MenuItem _viewMenuItem;
        private readonly MenuItem _runMenuItem;
        private readonly MenuItem _helpMenuItem;
        private readonly MenuItem _darkModeMenuItem;
        private readonly MenuItem _lightModeMenuItem;
        private readonly MenuItem _wordWrapMenuItem;
        private readonly Button _searchBoxBtn;
        private readonly TextBlock _searchBoxGlyph;
        private readonly TextBlock _searchBoxText;
        private readonly TextBlock _searchBoxKeys;
        private readonly Button _checkBtn;
        private readonly Button _buildBtn;
        private readonly Button _runButton;
        private readonly Border _headerSeparator;
        private readonly Button _modeToggleBtn;

        // 2. Rail + sidebar
        private readonly Grid _mainGrid;
        private ColumnDefinition _sidebarCol;
        private readonly Border _railBorder;
        private readonly Button _railExplorerBtn;
        private readonly Button _railOutlineBtn;
        private readonly Button _railEdkBtn;
        private readonly Button _railTemplatesBtn;
        private readonly Button _railDockBtn;
        private readonly Button _railShortcutsBtn;

        private readonly Border _sidebarBorder;
        private readonly TextBlock _sidebarHeaderText;
        private readonly Button _sidebarOpenFolderBtn;
        private readonly Button _sidebarRefreshBtn;
        private readonly Button _sidebarCollapseBtn;
        private readonly Grid _sidebarContentHost;
        private readonly TreeView _fileTree;
        private readonly ListBox _outlineList;
        private readonly ListBox _edkSidebarList;
        private readonly ListBox _templatesSidebarList;
        private readonly GridSplitter _vSplit;

        // 3. Tabs + breadcrumb + editor + find
        private readonly Grid _rightGrid;
        private RowDefinition _dockRow;
        private readonly Border _tabStripBar;
        private readonly StackPanel _openTabsPanel;
        private readonly Border _breadcrumbBar;
        private readonly StackPanel _breadcrumbPanel;

        private readonly Grid _editorHostGrid;
        private readonly Grid _editorContainer;
        private readonly Border _gutterBorder;
        private readonly Border _editorBackdropBorder;
        private readonly Grid _editorStageGrid;
        private readonly Canvas _activeLineCanvas;
        private readonly Border _activeLineBand;
        private readonly ScrollViewer _highlightScroll;
        private readonly TextBlock _highlightBlock;
        private readonly TextBox _editor;
        private readonly TextBlock _lineNumbers;
        private readonly ScrollViewer _lineNumberScroll;
        private ScrollViewer _editorScroll;

        private readonly Border _findBarBorder;
        private readonly Border _findInputBorder;
        private readonly TextBlock _findGlyph;
        private readonly TextBox _findInput;
        private readonly TextBlock _findPlaceholder;
        private readonly TextBlock _findMatchLabel;
        private readonly Button _findPrevBtn;
        private readonly Button _findNextBtn;
        private readonly Button _findCloseBtn;

        // 4. Bottom panel
        private readonly GridSplitter _hSplit;
        private readonly Border _dockBorder;
        private readonly Grid _dockGrid;
        private readonly Button _clearConsoleBtn;
        private readonly Button _collapseDockBtn;
        private readonly TabControl _bottomTabs;
        private readonly TabItem _consoleTab;
        private readonly TabItem _diagnosticsTab;
        private readonly TabItem _bytecodeTab;
        private readonly TabItem _edkModulesTab;
        private readonly TextBox _consoleBox;
        private readonly ListBox _diagnosticsList;
        private readonly TextBox _bytecodeBox;
        private readonly Grid _edkModulesContainer;
        private readonly Border _edkHeaderBorder;
        private readonly ListBox _edkModulesList;

        // 5. Status bar
        private readonly Border _statusBar;
        private readonly Button _badgeBtn;
        private readonly Ellipse _badgeDot;
        private readonly TextBlock _badgeText;
        private readonly TextBlock _statusText;
        private readonly TextBlock _cursorText;

        // Overlays
        private readonly Grid _quickOverlay;
        private readonly Border _quickCardBorder;
        private readonly Border _quickInputBorder;
        private readonly TextBlock _quickGlyph;
        private readonly TextBox _quickSearchInput;
        private readonly TextBlock _quickPlaceholder;
        private readonly ListBox _quickResultsList;
        private readonly TextBlock _quickHintText;

        private readonly Grid _shortcutsOverlay;
        private readonly Border _shortcutsCard;
        private readonly StackPanel _shortcutsList;
        private readonly TextBlock _shortcutsTitle;

        private readonly DispatcherTimer _analyzeTimer;

        public UiColorMode CurrentColorMode { get { return _colorMode; } }
        public SyntaxThemeKind CurrentSyntaxTheme { get { return _syntaxTheme; } }
        public double EditorFontSize { get { return _editorFontSize; } }
        public bool WordWrapEnabled { get { return _wordWrapEnabled; } }
        public int OpenFileTabCount { get { return _openTabs.Count; } }
        public string ActiveFileTabTitle { get { return _activeTab != null ? _activeTab.Title : string.Empty; } }
        public int DockTabCount { get { return _bottomTabs.Items.Count; } }
        public int SelectedDockTabIndex { get { return _bottomTabs.SelectedIndex; } }
        public int EdkModuleCount { get { return _discoveredEdkModules.Count; } }
        public string StatusBarRightText { get { return _cursorText.Text; } }
        public string StatusBadgeText { get { return _badgeText.Text; } }
        public string BreadcrumbText { get { return _breadcrumbPlainText; } }
        public Brush EditorBackgroundBrush { get { return _editorBackdropBorder.Background; } }
        public Brush RunButtonBackgroundBrush { get { return _runButton.Background; } }
        public Brush KeywordLegendBrush { get { return ThemeManager.GetSyntaxPalette(_syntaxTheme).Keyword; } }
        public int RecentFileCount { get { return _recentFiles.Count; } }
        public string WorkspaceRootPath { get { return _workspaceRoot; } }
        public int ActiveHighlightRunCount { get { return _highlightBlock.Inlines.Count; } }
        public int MenuCount { get { return _menuBar.Items.Count; } }
        public bool IsMenuBarVisible { get { return _menuBar.Visibility == Visibility.Visible; } }
        public bool IsEditorSyntaxHighlighted { get { return _highlightBlock.Inlines.Count > 0; } }
        public string ConsoleText { get { return _consoleBox.Text; } }
        public string EditorText { get { return _editor.Text; } }

        public bool IsSidebarOpen { get { return _isSidebarOpen; } }
        public SidebarPanelKind ActiveSidebarPanel { get { return _activeSidebarPanel; } }
        public bool IsDockOpen { get { return _isDockOpen; } }
        public bool IsFindBarOpen { get { return _isFindBarOpen; } }
        public bool IsQuickSwitcherOpen { get { return _isQuickSwitcherOpen; } }
        public bool IsShortcutsOverlayOpen { get { return _isShortcutsOpen; } }
        public int CaretIndex { get { return _editor.CaretIndex; } }
        public string SelectedEditorText { get { return _editor.SelectedText; } }

        public EraIdeWindow(string workspaceRoot)
        {
            _workspaceRoot = string.IsNullOrEmpty(workspaceRoot)
                ? Environment.CurrentDirectory
                : System.IO.Path.GetFullPath(workspaceRoot);
            _colorMode = UiColorMode.Dark;
            _syntaxTheme = SyntaxThemeKind.EraNeon;
            _editorFontSize = EditorHelper.DefaultFontSize;
            _wordWrapEnabled = false;
            _lastCursorLine = 1;
            _lastCursorCol = 1;
            _activeSymbolName = string.Empty;
            _breadcrumbPlainText = string.Empty;

            _isSidebarOpen = true;
            _activeSidebarPanel = SidebarPanelKind.Explorer;
            _sidebarWidth = 250;
            _isDockOpen = false;
            _dockHeight = 210;

            _badgeKind = StatusBadgeKind.Ready;
            _badgeLabel = "Ready";

            _openTabs = new List<OpenEditorTab>();
            _discoveredEdkModules = new List<EdkModuleRowInfo>();
            _recentFiles = new List<string>();
            _ghostButtons = new List<Button>();
            _iconButtons = new List<Button>();
            _edkHeaderTexts = new List<TextBlock>();
            _syntaxThemeMenuItems = new List<MenuItem>();

            UiPalette initialUi = ThemeManager.GetUiPalette(_colorMode);
            _ghostStyle = ThemeManager.CreateGhostButtonStyle(initialUi);
            _listItemStyle = ThemeManager.CreateListItemStyle(initialUi);
            _overlayEditorStyle = CreateOverlayEditorStyle();
            _dockTabItemStyle = CreateFlatTabItemStyle();

            Title = "ERA UDE";
            Width = 1320;
            Height = 840;
            MinWidth = 900;
            MinHeight = 580;
            FontFamily = new FontFamily("Segoe UI");
            FontSize = 12.5;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            UseLayoutRounding = true;

            ImageSource windowIcon = ProjectTreeHelper.TryLoadWindowIcon(_workspaceRoot);
            if (windowIcon != null)
            {
                Icon = windowIcon;
            }

            _topBar = new Border();
            _brandTitle = new TextBlock();
            _menuBar = new Menu();
            _fileMenuItem = new MenuItem();
            _newFromTemplateMenuItem = new MenuItem();
            _recentFilesMenuItem = new MenuItem();
            _editMenuItem = new MenuItem();
            _viewMenuItem = new MenuItem();
            _runMenuItem = new MenuItem();
            _helpMenuItem = new MenuItem();
            _darkModeMenuItem = new MenuItem();
            _lightModeMenuItem = new MenuItem();
            _wordWrapMenuItem = new MenuItem();
            _searchBoxBtn = new Button();
            _searchBoxGlyph = new TextBlock();
            _searchBoxText = new TextBlock();
            _searchBoxKeys = new TextBlock();
            _checkBtn = new Button();
            _buildBtn = new Button();
            _runButton = new Button();
            _headerSeparator = new Border();
            _modeToggleBtn = new Button();

            _mainGrid = new Grid();
            _railBorder = new Border();
            _railExplorerBtn = new Button();
            _railOutlineBtn = new Button();
            _railEdkBtn = new Button();
            _railTemplatesBtn = new Button();
            _railDockBtn = new Button();
            _railShortcutsBtn = new Button();

            _sidebarBorder = new Border();
            _sidebarHeaderText = new TextBlock();
            _sidebarOpenFolderBtn = new Button();
            _sidebarRefreshBtn = new Button();
            _sidebarCollapseBtn = new Button();
            _sidebarContentHost = new Grid();
            _fileTree = new TreeView();
            _outlineList = new ListBox();
            _edkSidebarList = new ListBox();
            _templatesSidebarList = new ListBox();
            _vSplit = new GridSplitter();

            _rightGrid = new Grid();
            _tabStripBar = new Border();
            _openTabsPanel = new StackPanel();
            _breadcrumbBar = new Border();
            _breadcrumbPanel = new StackPanel();

            _editorHostGrid = new Grid();
            _editorContainer = new Grid();
            _gutterBorder = new Border();
            _editorBackdropBorder = new Border();
            _editorStageGrid = new Grid();
            _activeLineCanvas = new Canvas();
            _activeLineBand = new Border();
            _highlightScroll = new ScrollViewer();
            _highlightBlock = new TextBlock();
            _editor = new TextBox();
            _lineNumbers = new TextBlock();
            _lineNumberScroll = new ScrollViewer();

            _findBarBorder = new Border();
            _findInputBorder = new Border();
            _findGlyph = new TextBlock();
            _findInput = new TextBox();
            _findPlaceholder = new TextBlock();
            _findMatchLabel = new TextBlock();
            _findPrevBtn = new Button();
            _findNextBtn = new Button();
            _findCloseBtn = new Button();

            _hSplit = new GridSplitter();
            _dockBorder = new Border();
            _dockGrid = new Grid();
            _clearConsoleBtn = new Button();
            _collapseDockBtn = new Button();
            _bottomTabs = new TabControl();
            _consoleTab = new TabItem();
            _diagnosticsTab = new TabItem();
            _bytecodeTab = new TabItem();
            _edkModulesTab = new TabItem();
            _consoleBox = new TextBox();
            _diagnosticsList = new ListBox();
            _bytecodeBox = new TextBox();
            _edkModulesContainer = new Grid();
            _edkHeaderBorder = new Border();
            _edkModulesList = new ListBox();

            _statusBar = new Border();
            _badgeBtn = new Button();
            _badgeDot = new Ellipse();
            _badgeText = new TextBlock();
            _statusText = new TextBlock();
            _cursorText = new TextBlock();

            _quickOverlay = new Grid();
            _quickCardBorder = new Border();
            _quickInputBorder = new Border();
            _quickGlyph = new TextBlock();
            _quickSearchInput = new TextBox();
            _quickPlaceholder = new TextBlock();
            _quickResultsList = new ListBox();
            _quickHintText = new TextBlock();

            _shortcutsOverlay = new Grid();
            _shortcutsCard = new Border();
            _shortcutsList = new StackPanel();
            _shortcutsTitle = new TextBlock();

            _analyzeTimer = new DispatcherTimer();
            _analyzeTimer.Interval = TimeSpan.FromMilliseconds(250);
            _analyzeTimer.Tick += OnAnalyzeTimerTick;

            BuildLayout();
            BindEvents();
            ApplyTheme();
            ApplySidebarState();
            ApplyDockState();
            RefreshWorkspaceTree();
            LoadSampleSnippet();
            SetStatusMessage("Ready");
        }

        // =====================================================================
        // Public API (used by tests and by the menus / shortcuts)
        // =====================================================================

        public IList<string> GetDiscoveredEdkModuleNames()
        {
            var names = new List<string>(_discoveredEdkModules.Count);
            for (int i = 0; i < _discoveredEdkModules.Count; i++)
            {
                names.Add(_discoveredEdkModules[i].ModuleName);
            }
            return names;
        }

        public void SetColorMode(UiColorMode mode)
        {
            _colorMode = mode;
            _syntaxTheme = ThemeManager.ResolveAutoSyntaxTheme(mode, _syntaxTheme);
            ApplyTheme();
        }

        public void SetSyntaxTheme(SyntaxThemeKind theme)
        {
            _syntaxTheme = theme;
            ApplyTheme();
        }

        public void IncreaseFontSize()
        {
            SetEditorFontSize(_editorFontSize + 1.0);
        }

        public void DecreaseFontSize()
        {
            SetEditorFontSize(_editorFontSize - 1.0);
        }

        public void SetEditorFontSize(double fontSize)
        {
            _editorFontSize = EditorHelper.ClampFontSize(fontSize);
            _editor.FontSize = _editorFontSize;
            _highlightBlock.FontSize = _editorFontSize;
            _lineNumbers.FontSize = _editorFontSize;
            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();
        }

        public void ToggleWordWrap()
        {
            SetWordWrap(!_wordWrapEnabled);
        }

        public void SetWordWrap(bool enabled)
        {
            _wordWrapEnabled = enabled;
            _editor.TextWrapping = enabled ? TextWrapping.Wrap : TextWrapping.NoWrap;
            _editor.HorizontalScrollBarVisibility = enabled ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Auto;
            _highlightBlock.TextWrapping = enabled ? TextWrapping.Wrap : TextWrapping.NoWrap;
            if (!enabled)
            {
                _highlightBlock.Width = double.NaN;
            }
            else if (_editorScroll != null && _editorScroll.ViewportWidth > 0)
            {
                _highlightBlock.Width = _editorScroll.ViewportWidth;
            }
            _wordWrapMenuItem.IsChecked = enabled;
            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();
        }

        public void SetSidebarOpen(bool open)
        {
            _isSidebarOpen = open;
            ApplySidebarState();
        }

        public void ToggleSidebar()
        {
            SetSidebarOpen(!_isSidebarOpen);
        }

        public void SelectSidebarPanel(SidebarPanelKind panel)
        {
            if (_isSidebarOpen && _activeSidebarPanel == panel)
            {
                return;
            }
            _activeSidebarPanel = panel;
            _isSidebarOpen = true;
            ApplySidebarState();
        }

        public void SetDockOpen(bool open)
        {
            _isDockOpen = open;
            ApplyDockState();
        }

        public void ToggleDock()
        {
            SetDockOpen(!_isDockOpen);
        }

        public void OpenFindBar()
        {
            _isFindBarOpen = true;
            _findBarBorder.Visibility = Visibility.Visible;
            if (!string.IsNullOrEmpty(_editor.SelectedText) &&
                _editor.SelectedText.IndexOf('\n') < 0 &&
                _editor.SelectedText.Length <= 80)
            {
                _suppressFindEvents = true;
                _findInput.Text = _editor.SelectedText;
                _suppressFindEvents = false;
            }
            UpdatePlaceholder(_findInput, _findPlaceholder);
            _findInput.Focus();
            _findInput.SelectAll();
            UpdateFindMatchCountLabel(_findInput.Text);
        }

        public void CloseFindBar()
        {
            _isFindBarOpen = false;
            _findBarBorder.Visibility = Visibility.Collapsed;
            _editor.Focus();
        }

        public bool FindTextInEditor(string query)
        {
            return FindNext(query);
        }

        public bool FindNext(string query)
        {
            return FindCore(query, true);
        }

        public bool FindPrevious(string query)
        {
            return FindCore(query, false);
        }

        public void OpenQuickSwitcher()
        {
            CloseShortcutsOverlay();
            _isQuickSwitcherOpen = true;
            _quickOverlay.Visibility = Visibility.Visible;
            _suppressQuickEvents = true;
            _quickSearchInput.Text = string.Empty;
            _suppressQuickEvents = false;
            UpdatePlaceholder(_quickSearchInput, _quickPlaceholder);
            PopulateQuickSwitcherList(string.Empty);
            _quickSearchInput.Focus();
        }

        public void CloseQuickSwitcher()
        {
            if (!_isQuickSwitcherOpen)
            {
                return;
            }
            _isQuickSwitcherOpen = false;
            _quickOverlay.Visibility = Visibility.Collapsed;
            _editor.Focus();
        }

        public void OpenShortcutsOverlay()
        {
            CloseQuickSwitcher();
            _isShortcutsOpen = true;
            _shortcutsOverlay.Visibility = Visibility.Visible;
            _shortcutsCard.Focus();
        }

        public void CloseShortcutsOverlay()
        {
            if (!_isShortcutsOpen)
            {
                return;
            }
            _isShortcutsOpen = false;
            _shortcutsOverlay.Visibility = Visibility.Collapsed;
            _editor.Focus();
        }

        public IList<string> SearchQuickItems(string query)
        {
            List<QuickSwitchEntry> entries = BuildQuickSwitchEntries(query);
            var results = new List<string>(entries.Count);
            for (int i = 0; i < entries.Count; i++)
            {
                results.Add(entries[i].DisplayLabel);
            }
            return results;
        }

        public void OpenFileInEditor(string path, bool isReadOnly)
        {
            LoadFile(path, isReadOnly);
        }

        public void SelectDockTab(int index)
        {
            if (index >= 0 && index < _bottomTabs.Items.Count)
            {
                _bottomTabs.SelectedIndex = index;
                SetDockOpen(true);
                UpdateDockTabStyles();
            }
        }

        public void SetWorkspaceFolder(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath))
            {
                return;
            }
            string fullDir = System.IO.Path.GetFullPath(folderPath);
            if (!Directory.Exists(fullDir))
            {
                return;
            }
            _workspaceRoot = fullDir;
            RefreshWorkspaceTree();
            UpdateProjectWidget();
            RebuildBreadcrumbUi();
            SetStatusMessage("Opened folder " + GetWorkspaceDisplayName());
        }

        public bool SaveFileToPath(string targetPath)
        {
            if (string.IsNullOrEmpty(targetPath))
            {
                return false;
            }

            try
            {
                string fullPath = System.IO.Path.GetFullPath(targetPath);
                string dir = System.IO.Path.GetDirectoryName(fullPath);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string content = _editor.Text ?? string.Empty;
                File.WriteAllText(fullPath, content, new UTF8Encoding(false));

                _currentFilePath = fullPath;
                _isReadOnlyFile = false;
                _isDirty = false;
                _editor.IsReadOnly = false;

                if (_activeTab != null)
                {
                    _activeTab.Key = fullPath;
                    _activeTab.FilePath = fullPath;
                    _activeTab.Title = System.IO.Path.GetFileName(fullPath);
                    _activeTab.Content = content;
                    _activeTab.IsDirty = false;
                    _activeTab.IsReadOnly = false;
                }

                RecordRecentFilePath(fullPath);
                UpdateFileHeader();
                RefreshWorkspaceTree();
                RunAnalyze();
                SetStatusMessage("Saved " + System.IO.Path.GetFileName(fullPath));
                return true;
            }
            catch (Exception ex)
            {
                SetStatusMessage("Could not save: " + ex.Message);
                return false;
            }
        }

        public void CreateNewUntitledFile()
        {
            _untitledCounter++;
            string title = string.Format(CultureInfo.InvariantCulture, "<untitled-{0}.era>", _untitledCounter);
            string key = "untitled://" + _untitledCounter.ToString(CultureInfo.InvariantCulture);
            StarterTemplate blank = EnterpriseTemplates.FindById("blank");
            string code = blank != null
                ? blank.Code
                : "// New ERA source file\r\nfunction main {\r\n    print 0;\r\n}\r\n";
            OpenOrActivateTab(key, null, title, code, false, true);
            SetStatusMessage("New file");
        }

        public bool LoadTemplateById(string templateId)
        {
            if (string.IsNullOrEmpty(templateId))
            {
                return false;
            }
            StarterTemplate tmpl = EnterpriseTemplates.FindById(templateId);
            if (tmpl == null)
            {
                return false;
            }
            string title = string.IsNullOrEmpty(tmpl.SuggestedFileName) ? (tmpl.Id + ".era") : tmpl.SuggestedFileName;
            string key = "template://" + tmpl.Id;
            OpenOrActivateTab(key, null, title, tmpl.Code, false, true);
            SetStatusMessage("Opened template " + tmpl.DisplayName);
            return true;
        }

        public void ClearConsole()
        {
            _consoleBox.Clear();
            SetStatusMessage("Output cleared");
        }

        public void RunProgram()
        {
            RunCurrentProgram();
        }

        public void NewFile()
        {
            CreateNewUntitledFile();
        }

        // =====================================================================
        // Theme
        // =====================================================================

        public void ApplyTheme()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            _ghostStyle = ThemeManager.CreateGhostButtonStyle(ui);
            _listItemStyle = ThemeManager.CreateListItemStyle(ui);

            Resources[typeof(ScrollBar)] = ThemeManager.CreateScrollBarStyle(ui);
            Resources[typeof(ToolTip)] = ThemeManager.CreateToolTipStyle(ui);
            Resources[SystemColors.ControlBrushKey] = ui.Editor;

            Background = ui.Chrome;
            Foreground = ui.Text;
            NativeTitleBar.SetDarkMode(this, _colorMode == UiColorMode.Dark);

            for (int i = 0; i < _ghostButtons.Count; i++)
            {
                Button btn = _ghostButtons[i];
                btn.Style = _ghostStyle;
                btn.Background = Brushes.Transparent;
                btn.Foreground = ui.Text;
                btn.BorderBrush = Brushes.Transparent;
            }
            for (int i = 0; i < _iconButtons.Count; i++)
            {
                Button btn = _iconButtons[i];
                btn.Style = _ghostStyle;
                btn.Background = Brushes.Transparent;
                btn.Foreground = ui.Muted;
                btn.BorderBrush = Brushes.Transparent;
            }

            // 1. Header
            _topBar.Background = ui.Chrome;
            _topBar.BorderBrush = ui.Border;
            _brandTitle.Foreground = ui.Text;
            _projectWidgetBtn.Style = _ghostStyle;
            _projectWidgetBtn.Background = Brushes.Transparent;
            _projectWidgetBtn.Foreground = ui.Text;
            _projectBadge.Background = ui.Accent;
            _projectBadgeText.Foreground = ui.AccentFg;
            _projectNameText.Foreground = ui.Text;
            _projectChevron.Foreground = ui.Muted;

            _menuBar.Style = ThemeManager.CreateTopMenuStyle(ui);
            _menuBar.Background = Brushes.Transparent;
            _menuBar.BorderThickness = new Thickness(0);
            _menuBar.Padding = new Thickness(0);
            ApplyMenuTreeStyles(_menuBar.Items, ui);

            _searchBoxBtn.Style = _ghostStyle;
            _searchBoxBtn.Background = ui.PillSurface;
            _searchBoxBtn.BorderBrush = ui.Border;
            _searchBoxGlyph.Foreground = ui.Muted;
            _searchBoxText.Foreground = ui.Muted;
            _searchBoxKeys.Foreground = ui.Muted;

            _runButton.Style = _ghostStyle;
            _runButton.Background = ui.Accent;
            _runButton.Foreground = ui.AccentFg;
            _runButton.BorderBrush = ui.Accent;

            _headerSeparator.Background = ui.Border;
            ConfigureModeToggleContent();

            // 2. Rail + sidebar
            _railBorder.Background = ui.Chrome;
            _railBorder.BorderBrush = ui.Border;
            ApplyRailButtonThemes(ui);

            _sidebarBorder.Background = ui.Chrome;
            _sidebarBorder.BorderBrush = ui.Border;
            _sidebarHeaderText.Foreground = ui.Text;

            ProjectTreeHelper.ApplyTreeTheme(_fileTree, ui);
            _fileTree.Background = Brushes.Transparent;

            ThemeList(_outlineList, ui);
            ThemeList(_edkSidebarList, ui);
            ThemeList(_templatesSidebarList, ui);
            RebuildEdkSidebarUi();
            RebuildTemplatesSidebarUi();
            RebuildOutlineItemsTheme(syn, ui);

            _vSplit.Background = Brushes.Transparent;
            _hSplit.Background = Brushes.Transparent;

            // 3. Tabs + breadcrumb + editor
            _tabStripBar.Background = ui.Chrome;
            _tabStripBar.BorderBrush = ui.Border;
            RebuildOpenTabsUi();

            _breadcrumbBar.Background = ui.Editor;

            _editorContainer.Background = ui.Editor;
            _editorBackdropBorder.Background = ui.Editor;
            _gutterBorder.Background = ui.Editor;
            _lineNumberScroll.Background = ui.Editor;
            _lineNumbers.Foreground = ui.Muted;

            _activeLineBand.Background = ui.ActiveLine;
            _activeLineBand.BorderBrush = Brushes.Transparent;

            _editor.Background = Brushes.Transparent;
            _editor.Foreground = Brushes.Transparent;
            _editor.CaretBrush = ui.Accent;
            _editor.SelectionBrush = ui.Selection;
            _editor.SelectionOpacity = 0.6;

            _findBarBorder.Background = ui.Panel;
            _findBarBorder.BorderBrush = ui.Border;
            ThemeInputBox(_findInputBorder, _findInput, _findPlaceholder, _findGlyph, ui);
            _findMatchLabel.Foreground = ui.Muted;

            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();

            // 4. Bottom panel
            _dockBorder.Background = ui.Chrome;
            _dockBorder.BorderBrush = ui.Border;
            _bottomTabs.Style = CreateDockTabControlStyle(ui);
            _bottomTabs.Background = ui.Chrome;
            _bottomTabs.BorderBrush = ui.Border;
            UpdateDockTabStyles();

            _consoleBox.Background = ui.Editor;
            _consoleBox.Foreground = ui.Text;
            _consoleBox.CaretBrush = ui.Accent;
            _consoleBox.SelectionBrush = ui.Selection;

            ThemeList(_diagnosticsList, ui);
            _diagnosticsList.Background = ui.Editor;

            _bytecodeBox.Background = ui.Editor;
            _bytecodeBox.Foreground = syn.Operator;
            _bytecodeBox.CaretBrush = ui.Accent;
            _bytecodeBox.SelectionBrush = ui.Selection;

            _edkModulesContainer.Background = ui.Editor;
            _edkHeaderBorder.Background = ui.Editor;
            _edkHeaderBorder.BorderBrush = ui.Border;
            for (int i = 0; i < _edkHeaderTexts.Count; i++)
            {
                _edkHeaderTexts[i].Foreground = ui.Muted;
            }
            ThemeList(_edkModulesList, ui);
            _edkModulesList.Background = ui.Editor;
            RebuildEdkModulesUi();

            // 5. Status bar
            _statusBar.Background = ui.Chrome;
            _statusBar.BorderBrush = ui.Border;
            _statusText.Foreground = ui.Muted;
            _cursorText.Foreground = ui.Muted;
            ApplyBadgeTheme(ui);
            RebuildBreadcrumbUi();
            UpdateStatusBarRight();

            // Overlays
            _quickOverlay.Background = new SolidColorBrush(_colorMode == UiColorMode.Dark
                ? Color.FromArgb(140, 4, 6, 10)
                : Color.FromArgb(90, 15, 23, 42));
            _quickCardBorder.Background = ui.Panel;
            _quickCardBorder.BorderBrush = ui.Border;
            ThemeInputBox(_quickInputBorder, _quickSearchInput, _quickPlaceholder, _quickGlyph, ui);
            ThemeList(_quickResultsList, ui);
            _quickHintText.Foreground = ui.Muted;
            if (_isQuickSwitcherOpen)
            {
                PopulateQuickSwitcherList(_quickSearchInput.Text);
            }

            _shortcutsOverlay.Background = _quickOverlay.Background;
            _shortcutsCard.Background = ui.Panel;
            _shortcutsCard.BorderBrush = ui.Border;
            _shortcutsTitle.Foreground = ui.Text;
            BuildShortcutsList(ui);

            SyncViewMenuChecks();
        }

        private void ThemeList(ListBox list, UiPalette ui)
        {
            list.Background = Brushes.Transparent;
            list.Foreground = ui.Text;
            list.BorderThickness = new Thickness(0);
            list.ItemContainerStyle = _listItemStyle;
            list.Resources[typeof(ListBoxItem)] = _listItemStyle;
            for (int i = 0; i < list.Items.Count; i++)
            {
                var item = list.Items[i] as ListBoxItem;
                if (item != null)
                {
                    item.Style = _listItemStyle;
                }
            }
        }

        private static void ThemeInputBox(Border host, TextBox input, TextBlock placeholder, TextBlock glyph, UiPalette ui)
        {
            host.Background = ui.Editor;
            host.BorderBrush = ui.Border;
            input.Background = Brushes.Transparent;
            input.Foreground = ui.Text;
            input.CaretBrush = ui.Accent;
            input.SelectionBrush = ui.Accent;
            placeholder.Foreground = ui.Muted;
            glyph.Foreground = ui.Muted;
        }

        private void ConfigureModeToggleContent()
        {
            bool dark = _colorMode == UiColorMode.Dark;
            _modeToggleBtn.Content = CreateGlyph(dark ? GlyphSun : GlyphMoon, 14);
            _modeToggleBtn.ToolTip = dark ? "Switch to light theme" : "Switch to dark theme";
        }

        private void SyncViewMenuChecks()
        {
            _darkModeMenuItem.IsChecked = _colorMode == UiColorMode.Dark;
            _lightModeMenuItem.IsChecked = _colorMode == UiColorMode.Light;
            _wordWrapMenuItem.IsChecked = _wordWrapEnabled;
            for (int i = 0; i < _syntaxThemeMenuItems.Count; i++)
            {
                MenuItem mi = _syntaxThemeMenuItems[i];
                mi.IsChecked = mi.Tag is SyntaxThemeKind && (SyntaxThemeKind)mi.Tag == _syntaxTheme;
            }
        }

        // =====================================================================
        // Layout
        // =====================================================================

        private void BuildLayout()
        {
            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(44) });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });

            BuildHeader();
            Grid.SetRow(_topBar, 0);
            rootGrid.Children.Add(_topBar);

            BuildWorkspace();
            Grid.SetRow(_mainGrid, 1);
            rootGrid.Children.Add(_mainGrid);

            BuildStatusBar();
            Grid.SetRow(_statusBar, 2);
            rootGrid.Children.Add(_statusBar);

            BuildQuickSwitcherOverlay();
            Grid.SetRowSpan(_quickOverlay, 3);
            Panel.SetZIndex(_quickOverlay, 50);
            rootGrid.Children.Add(_quickOverlay);

            BuildShortcutsOverlay();
            Grid.SetRowSpan(_shortcutsOverlay, 3);
            Panel.SetZIndex(_shortcutsOverlay, 60);
            rootGrid.Children.Add(_shortcutsOverlay);

            Content = rootGrid;
        }

        private void BuildHeader()
        {
            BuildMenus();

            _topBar.BorderThickness = new Thickness(0, 0, 0, 1);
            _topBar.Padding = new Thickness(12, 0, 10, 0);

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left: logo + name + menu bar
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            ImageSource logo = ProjectTreeHelper.TryLoadIconWithFallback(_workspaceRoot, "era-logo-32.png", "era-logo-16.png");
            if (logo != null)
            {
                left.Children.Add(new Image
                {
                    Source = logo,
                    Width = 20,
                    Height = 20,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            _brandTitle.Text = "ERA";
            _brandTitle.FontWeight = FontWeights.Bold;
            _brandTitle.FontSize = 14;
            _brandTitle.VerticalAlignment = VerticalAlignment.Center;
            _brandTitle.Margin = new Thickness(0, 0, 14, 0);
            left.Children.Add(_brandTitle);

            _menuBar.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(_menuBar);

            // Project widget (as in IntelliJ's main toolbar): which folder is open, click to switch
            _projectBadge.Width = 20;
            _projectBadge.Height = 20;
            _projectBadge.CornerRadius = new CornerRadius(5);
            _projectBadge.Margin = new Thickness(0, 0, 8, 0);
            _projectBadge.VerticalAlignment = VerticalAlignment.Center;
            _projectBadgeText.FontSize = 9.5;
            _projectBadgeText.FontWeight = FontWeights.Bold;
            _projectBadgeText.HorizontalAlignment = HorizontalAlignment.Center;
            _projectBadgeText.VerticalAlignment = VerticalAlignment.Center;
            _projectBadge.Child = _projectBadgeText;

            _projectNameText.FontSize = 12.5;
            _projectNameText.FontWeight = FontWeights.SemiBold;
            _projectNameText.VerticalAlignment = VerticalAlignment.Center;
            _projectNameText.MaxWidth = 220;
            _projectNameText.TextTrimming = TextTrimming.CharacterEllipsis;

            _projectChevron.Text = GlyphDown;
            _projectChevron.FontFamily = new FontFamily(IconFont);
            _projectChevron.FontSize = 9;
            _projectChevron.Margin = new Thickness(8, 1, 0, 0);
            _projectChevron.VerticalAlignment = VerticalAlignment.Center;

            var projectRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            projectRow.Children.Add(_projectBadge);
            projectRow.Children.Add(_projectNameText);
            projectRow.Children.Add(_projectChevron);
            _projectWidgetBtn.Content = projectRow;
            _projectWidgetBtn.Height = 30;
            _projectWidgetBtn.Padding = new Thickness(6, 0, 10, 0);
            _projectWidgetBtn.Margin = new Thickness(10, 0, 0, 0);
            _projectWidgetBtn.BorderThickness = new Thickness(0);
            _projectWidgetBtn.Cursor = Cursors.Hand;
            _projectWidgetBtn.Focusable = false;
            _projectWidgetBtn.VerticalAlignment = VerticalAlignment.Center;
            _projectWidgetBtn.Click += delegate { OpenWorkspaceFolderPrompt(); };
            left.Children.Add(_projectWidgetBtn);
            UpdateProjectWidget();
            Grid.SetColumn(left, 0);
            grid.Children.Add(left);

            // Center: one search box for files, templates and commands
            _searchBoxBtn.Width = 400;
            _searchBoxBtn.Height = 28;
            _searchBoxBtn.BorderThickness = new Thickness(1);
            _searchBoxBtn.Padding = new Thickness(10, 0, 10, 0);
            _searchBoxBtn.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _searchBoxBtn.Cursor = Cursors.IBeam;
            _searchBoxBtn.Focusable = false;
            _searchBoxBtn.ToolTip = "Search files, templates and commands (Ctrl+P)";
            _searchBoxBtn.Click += delegate { OpenQuickSwitcher(); };

            var searchRow = new DockPanel { LastChildFill = true, VerticalAlignment = VerticalAlignment.Center };
            _searchBoxGlyph.Text = GlyphSearch;
            _searchBoxGlyph.FontFamily = new FontFamily(IconFont);
            _searchBoxGlyph.FontSize = 12;
            _searchBoxGlyph.VerticalAlignment = VerticalAlignment.Center;
            _searchBoxGlyph.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(_searchBoxGlyph, Dock.Left);
            searchRow.Children.Add(_searchBoxGlyph);

            _searchBoxKeys.Text = "Ctrl+P";
            _searchBoxKeys.FontSize = 11;
            _searchBoxKeys.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(_searchBoxKeys, Dock.Right);
            searchRow.Children.Add(_searchBoxKeys);

            _searchBoxText.Text = "Search files, templates and commands";
            _searchBoxText.FontSize = 12;
            _searchBoxText.VerticalAlignment = VerticalAlignment.Center;
            _searchBoxText.TextTrimming = TextTrimming.CharacterEllipsis;
            searchRow.Children.Add(_searchBoxText);

            _searchBoxBtn.Content = searchRow;
            Grid.SetColumn(_searchBoxBtn, 1);
            grid.Children.Add(_searchBoxBtn);

            // Right: Check, Build, Run + theme toggle
            var right = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Right
            };

            ConfigureGhostButton(_checkBtn, GlyphCheck, "Check", "Check for problems (F7)", delegate { RunAnalyzeFromUser(); });
            ConfigureGhostButton(_buildBtn, GlyphBuild, "Build", "Compile to .erab bytecode (Ctrl+B)", delegate { BuildCurrentErab(); });
            right.Children.Add(_checkBtn);
            right.Children.Add(_buildBtn);

            _runButton.Content = CreateGlyphLabel(GlyphPlay, "Run", 11);
            _runButton.FontWeight = FontWeights.SemiBold;
            _runButton.Height = 28;
            _runButton.Padding = new Thickness(12, 0, 14, 0);
            _runButton.Margin = new Thickness(4, 0, 0, 0);
            _runButton.BorderThickness = new Thickness(1);
            _runButton.Cursor = Cursors.Hand;
            _runButton.ToolTip = "Compile and run on the ERA VM (F5)";
            _runButton.Click += delegate { RunCurrentProgram(); };
            right.Children.Add(_runButton);

            _headerSeparator.Width = 1;
            _headerSeparator.Height = 18;
            _headerSeparator.Margin = new Thickness(10, 0, 6, 0);
            _headerSeparator.VerticalAlignment = VerticalAlignment.Center;
            right.Children.Add(_headerSeparator);

            ConfigureIconButton(_modeToggleBtn, GlyphSun, "Switch theme", delegate
            {
                SetColorMode(_colorMode == UiColorMode.Dark ? UiColorMode.Light : UiColorMode.Dark);
            });
            right.Children.Add(_modeToggleBtn);

            Grid.SetColumn(right, 2);
            grid.Children.Add(right);

            _topBar.Child = grid;
        }

        private void BuildWorkspace()
        {
            _sidebarCol = new ColumnDefinition { Width = new GridLength(_sidebarWidth), MinWidth = 0 };
            _mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) }); // rail
            _mainGrid.ColumnDefinitions.Add(_sidebarCol);                                        // sidebar
            _mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // editor area

            BuildRail();
            Grid.SetColumn(_railBorder, 0);
            _mainGrid.Children.Add(_railBorder);

            BuildSidebar();
            Grid.SetColumn(_sidebarBorder, 1);
            _mainGrid.Children.Add(_sidebarBorder);

            // Thin, invisible resize handle on the sidebar's right edge
            _vSplit.Width = 5;
            _vSplit.HorizontalAlignment = HorizontalAlignment.Right;
            _vSplit.VerticalAlignment = VerticalAlignment.Stretch;
            _vSplit.ResizeBehavior = GridResizeBehavior.CurrentAndNext;
            _vSplit.ResizeDirection = GridResizeDirection.Columns;
            _vSplit.Margin = new Thickness(0, 0, -2, 0);
            _vSplit.Cursor = Cursors.SizeWE;
            _vSplit.DragCompleted += delegate
            {
                if (_sidebarCol.ActualWidth > 0)
                {
                    _sidebarWidth = _sidebarCol.ActualWidth;
                }
            };
            Grid.SetColumn(_vSplit, 1);
            Panel.SetZIndex(_vSplit, 5);
            _mainGrid.Children.Add(_vSplit);

            BuildEditorArea();
            Grid.SetColumn(_rightGrid, 2);
            _mainGrid.Children.Add(_rightGrid);
        }

        private void BuildRail()
        {
            _railBorder.BorderThickness = new Thickness(0, 0, 1, 0);
            var dock = new DockPanel { LastChildFill = false };

            var top = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 6, 0, 0) };
            ConfigureRailButton(_railExplorerBtn, GlyphFiles, "Files", "Files (Ctrl+\\ to hide)", delegate { HandleRailPanelClick(SidebarPanelKind.Explorer); });
            ConfigureRailButton(_railOutlineBtn, GlyphOutline, "Outline", "Functions in this file", delegate { HandleRailPanelClick(SidebarPanelKind.Outline); });
            ConfigureRailButton(_railEdkBtn, GlyphLibrary, "EDK", "EDK " + EdkVersion + " library (read-only)", delegate { HandleRailPanelClick(SidebarPanelKind.Edk); });
            ConfigureRailButton(_railTemplatesBtn, GlyphTemplates, "Starters", "Start from a template", delegate { HandleRailPanelClick(SidebarPanelKind.Templates); });
            top.Children.Add(_railExplorerBtn);
            top.Children.Add(_railOutlineBtn);
            top.Children.Add(_railEdkBtn);
            top.Children.Add(_railTemplatesBtn);
            DockPanel.SetDock(top, Dock.Top);
            dock.Children.Add(top);

            var bottom = new StackPanel { Orientation = Orientation.Vertical, Margin = new Thickness(0, 0, 0, 6) };
            ConfigureRailButton(_railDockBtn, GlyphPanel, "Output", "Show or hide the output panel (Ctrl+`)", delegate { ToggleDock(); });
            ConfigureRailButton(_railShortcutsBtn, GlyphKeyboard, "Keys", "Keyboard shortcuts (F1)", delegate { OpenShortcutsOverlay(); });
            bottom.Children.Add(_railDockBtn);
            bottom.Children.Add(_railShortcutsBtn);
            DockPanel.SetDock(bottom, Dock.Bottom);
            dock.Children.Add(bottom);

            _railBorder.Child = dock;
        }

        private void BuildSidebar()
        {
            _sidebarBorder.BorderThickness = new Thickness(0, 0, 1, 0);
            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var header = new DockPanel { Margin = new Thickness(14, 0, 6, 0), LastChildFill = true };
            var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            ConfigureIconButton(_sidebarOpenFolderBtn, GlyphOpenFolder, "Open folder (Ctrl+Shift+O)", delegate { OpenWorkspaceFolderPrompt(); });
            ConfigureIconButton(_sidebarRefreshBtn, GlyphRefresh, "Refresh", delegate { RefreshWorkspaceTree(); SetStatusMessage("Refreshed"); });
            ConfigureIconButton(_sidebarCollapseBtn, GlyphCollapse, "Hide sidebar (Ctrl+\\)", delegate { SetSidebarOpen(false); });
            actions.Children.Add(_sidebarOpenFolderBtn);
            actions.Children.Add(_sidebarRefreshBtn);
            actions.Children.Add(_sidebarCollapseBtn);
            DockPanel.SetDock(actions, Dock.Right);
            header.Children.Add(actions);

            _sidebarHeaderText.FontSize = 12.5;
            _sidebarHeaderText.FontWeight = FontWeights.SemiBold;
            _sidebarHeaderText.VerticalAlignment = VerticalAlignment.Center;
            _sidebarHeaderText.TextTrimming = TextTrimming.CharacterEllipsis;
            header.Children.Add(_sidebarHeaderText);
            Grid.SetRow(header, 0);
            grid.Children.Add(header);

            _fileTree.BorderThickness = new Thickness(0);
            _fileTree.Padding = new Thickness(6, 0, 4, 6);
            ScrollViewer.SetHorizontalScrollBarVisibility(_fileTree, ScrollBarVisibility.Disabled);
            _sidebarContentHost.Children.Add(_fileTree);

            ConfigureSidebarList(_outlineList);
            _outlineList.FontFamily = new FontFamily(CodeFont);
            _outlineList.FontSize = 12;
            _sidebarContentHost.Children.Add(_outlineList);

            ConfigureSidebarList(_edkSidebarList);
            _sidebarContentHost.Children.Add(_edkSidebarList);

            ConfigureSidebarList(_templatesSidebarList);
            _sidebarContentHost.Children.Add(_templatesSidebarList);

            Grid.SetRow(_sidebarContentHost, 1);
            grid.Children.Add(_sidebarContentHost);
            _sidebarBorder.Child = grid;
        }

        private static void ConfigureSidebarList(ListBox list)
        {
            list.BorderThickness = new Thickness(0);
            list.Padding = new Thickness(2, 0, 2, 6);
            list.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ScrollViewer.SetHorizontalScrollBarVisibility(list, ScrollBarVisibility.Disabled);
        }

        private void BuildEditorArea()
        {
            _dockRow = new RowDefinition { Height = GridLength.Auto, MinHeight = 0 };

            _rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });                  // tabs
            _rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) }); // editor
            _rightGrid.RowDefinitions.Add(_dockRow);                                                          // bottom panel

            // Tab strip
            _tabStripBar.BorderThickness = new Thickness(0, 0, 0, 1);
            var tabsScroll = new ScrollViewer
            {
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            tabsScroll.PreviewMouseWheel += delegate(object sender, MouseWheelEventArgs e)
            {
                tabsScroll.ScrollToHorizontalOffset(tabsScroll.HorizontalOffset - e.Delta);
                e.Handled = true;
            };
            _openTabsPanel.Orientation = Orientation.Horizontal;
            tabsScroll.Content = _openTabsPanel;
            _tabStripBar.Child = tabsScroll;
            Grid.SetRow(_tabStripBar, 0);
            _rightGrid.Children.Add(_tabStripBar);

            // Breadcrumb + editor
            var editorColumn = new Grid();
            editorColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
            editorColumn.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _breadcrumbBar.Padding = new Thickness(16, 0, 16, 0);
            _breadcrumbPanel.Orientation = Orientation.Horizontal;
            _breadcrumbPanel.VerticalAlignment = VerticalAlignment.Center;
            _breadcrumbBar.Child = _breadcrumbPanel;
            Grid.SetRow(_breadcrumbBar, 0);
            editorColumn.Children.Add(_breadcrumbBar);

            BuildEditorSurface();
            Grid.SetRow(_editorContainer, 1);
            editorColumn.Children.Add(_editorContainer);

            _editorHostGrid.Children.Add(editorColumn);
            BuildFindBar();
            _editorHostGrid.Children.Add(_findBarBorder);

            Grid.SetRow(_editorHostGrid, 1);
            _rightGrid.Children.Add(_editorHostGrid);

            // Invisible resize handle on the bottom panel's top edge
            _hSplit.Height = 5;
            _hSplit.HorizontalAlignment = HorizontalAlignment.Stretch;
            _hSplit.VerticalAlignment = VerticalAlignment.Top;
            _hSplit.ResizeDirection = GridResizeDirection.Rows;
            _hSplit.ResizeBehavior = GridResizeBehavior.PreviousAndCurrent;
            _hSplit.Margin = new Thickness(0, -2, 0, 0);
            _hSplit.Cursor = Cursors.SizeNS;
            _hSplit.DragCompleted += delegate
            {
                if (_dockRow.ActualHeight > 0)
                {
                    _dockHeight = _dockRow.ActualHeight;
                }
            };
            BuildBottomPanel();
            Grid.SetRow(_dockBorder, 2);
            _rightGrid.Children.Add(_dockBorder);

            Grid.SetRow(_hSplit, 2);
            Panel.SetZIndex(_hSplit, 5);
            _rightGrid.Children.Add(_hSplit);
        }

        private void BuildEditorSurface()
        {
            _editorContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
            _editorContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _lineNumbers.FontFamily = new FontFamily(CodeFont);
            _lineNumbers.FontSize = _editorFontSize;
            _lineNumbers.TextAlignment = TextAlignment.Right;
            _lineNumbers.Padding = new Thickness(6, 10, 14, 10);
            _lineNumbers.Opacity = 0.75;
            _lineNumbers.Text = "1";
            TextOptions.SetTextFormattingMode(_lineNumbers, TextFormattingMode.Display);

            _lineNumberScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _lineNumberScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _lineNumberScroll.Focusable = false;
            _lineNumberScroll.Content = _lineNumbers;

            _gutterBorder.BorderThickness = new Thickness(0);
            _gutterBorder.Child = _lineNumberScroll;
            Grid.SetColumn(_gutterBorder, 0);
            _editorContainer.Children.Add(_gutterBorder);

            _activeLineCanvas.ClipToBounds = true;
            _activeLineCanvas.IsHitTestVisible = false;
            _activeLineBand.BorderThickness = new Thickness(0);
            _activeLineBand.IsHitTestVisible = false;
            _activeLineBand.Height = _editorFontSize + 4.0;
            Canvas.SetLeft(_activeLineBand, 0.0);
            Canvas.SetTop(_activeLineBand, 10.0);
            _activeLineCanvas.Children.Add(_activeLineBand);
            _editorStageGrid.Children.Add(_activeLineCanvas);

            _highlightBlock.FontFamily = new FontFamily(CodeFont);
            _highlightBlock.FontSize = _editorFontSize;
            _highlightBlock.Padding = new Thickness(10);
            _highlightBlock.Margin = new Thickness(2, 0, 2, 0);
            _highlightBlock.TextWrapping = TextWrapping.NoWrap;
            _highlightBlock.Background = Brushes.Transparent;
            _highlightBlock.IsHitTestVisible = false;
            TextOptions.SetTextFormattingMode(_highlightBlock, TextFormattingMode.Display);

            _highlightScroll.IsHitTestVisible = false;
            _highlightScroll.Focusable = false;
            _highlightScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _highlightScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _highlightScroll.Background = Brushes.Transparent;
            _highlightScroll.BorderThickness = new Thickness(0);
            _highlightScroll.Padding = new Thickness(0);
            _highlightScroll.Content = _highlightBlock;
            _editorStageGrid.Children.Add(_highlightScroll);

            _editor.Style = _overlayEditorStyle;
            _editor.BorderThickness = new Thickness(0);
            _editor.FontFamily = new FontFamily(CodeFont);
            _editor.FontSize = _editorFontSize;
            _editor.AcceptsReturn = true;
            _editor.AcceptsTab = true;
            _editor.TextWrapping = TextWrapping.NoWrap;
            _editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _editor.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            _editor.Padding = new Thickness(10);
            _editor.Background = Brushes.Transparent;
            _editor.Foreground = Brushes.Transparent;
            _editor.SelectionOpacity = 0.28;
            TextOptions.SetTextFormattingMode(_editor, TextFormattingMode.Display);
            _editorStageGrid.Children.Add(_editor);

            _editorBackdropBorder.BorderThickness = new Thickness(0);
            _editorBackdropBorder.Child = _editorStageGrid;
            Grid.SetColumn(_editorBackdropBorder, 1);
            _editorContainer.Children.Add(_editorBackdropBorder);
        }

        private void BuildFindBar()
        {
            _findBarBorder.CornerRadius = new CornerRadius(8);
            _findBarBorder.BorderThickness = new Thickness(1);
            _findBarBorder.Padding = new Thickness(6);
            _findBarBorder.Margin = new Thickness(0, 34, 24, 0);
            _findBarBorder.HorizontalAlignment = HorizontalAlignment.Right;
            _findBarBorder.VerticalAlignment = VerticalAlignment.Top;
            _findBarBorder.Visibility = Visibility.Collapsed;
            _findBarBorder.Effect = CreateSoftShadow();
            Panel.SetZIndex(_findBarBorder, 12);

            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            BuildInputBox(_findInputBorder, _findGlyph, _findInput, _findPlaceholder, "Find in file", 210, 12.5);
            row.Children.Add(_findInputBorder);

            _findMatchLabel.FontSize = 11.5;
            _findMatchLabel.Margin = new Thickness(8, 0, 4, 0);
            _findMatchLabel.VerticalAlignment = VerticalAlignment.Center;
            _findMatchLabel.MinWidth = 56;
            row.Children.Add(_findMatchLabel);

            ConfigureIconButton(_findPrevBtn, GlyphUp, "Previous match (Shift+Enter)", delegate { FindPrevious(_findInput.Text); });
            ConfigureIconButton(_findNextBtn, GlyphDown, "Next match (Enter)", delegate { FindNext(_findInput.Text); });
            ConfigureIconButton(_findCloseBtn, GlyphClose, "Close (Esc)", delegate { CloseFindBar(); });
            row.Children.Add(_findPrevBtn);
            row.Children.Add(_findNextBtn);
            row.Children.Add(_findCloseBtn);

            _findBarBorder.Child = row;
        }

        private void BuildBottomPanel()
        {
            _dockBorder.BorderThickness = new Thickness(0, 1, 0, 0);
            _bottomTabs.BorderThickness = new Thickness(0);
            _bottomTabs.Padding = new Thickness(0);

            ConfigureReadOnlyTextBox(_consoleBox);
            ConfigureReadOnlyTextBox(_bytecodeBox);

            _diagnosticsList.BorderThickness = new Thickness(0);
            _diagnosticsList.Padding = new Thickness(4, 6, 4, 6);
            _diagnosticsList.HorizontalContentAlignment = HorizontalAlignment.Stretch;

            BuildEdkModulesPanel();

            ConfigureDockTab(_consoleTab, "Output", _consoleBox);
            ConfigureDockTab(_diagnosticsTab, "Problems", _diagnosticsList);
            ConfigureDockTab(_bytecodeTab, "Bytecode", _bytecodeBox);
            ConfigureDockTab(_edkModulesTab, "EDK modules", _edkModulesContainer);

            _bottomTabs.Items.Add(_consoleTab);
            _bottomTabs.Items.Add(_diagnosticsTab);
            _bottomTabs.Items.Add(_bytecodeTab);
            _bottomTabs.Items.Add(_edkModulesTab);
            _bottomTabs.SelectedIndex = 0;

            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 8, 0)
            };
            Panel.SetZIndex(buttons, 2);
            ConfigureIconButton(_clearConsoleBtn, GlyphClear, "Clear output (Ctrl+L)", delegate { ClearConsole(); });
            ConfigureIconButton(_collapseDockBtn, GlyphClose, "Hide panel (Ctrl+`)", delegate { SetDockOpen(false); });
            buttons.Children.Add(_clearConsoleBtn);
            buttons.Children.Add(_collapseDockBtn);

            _dockGrid.Children.Add(_bottomTabs);
            _dockGrid.Children.Add(buttons);
            _dockBorder.Child = _dockGrid;
        }

        private void BuildStatusBar()
        {
            _statusBar.BorderThickness = new Thickness(0, 1, 0, 0);
            _statusBar.Padding = new Thickness(6, 0, 14, 0);
            var dock = new DockPanel { LastChildFill = true };

            _cursorText.FontSize = 11.5;
            _cursorText.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(_cursorText, Dock.Right);
            dock.Children.Add(_cursorText);

            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _badgeDot.Width = 8;
            _badgeDot.Height = 8;
            _badgeDot.Margin = new Thickness(0, 0, 7, 0);
            _badgeDot.VerticalAlignment = VerticalAlignment.Center;
            _badgeText.FontSize = 11.5;
            _badgeText.FontWeight = FontWeights.SemiBold;
            _badgeText.VerticalAlignment = VerticalAlignment.Center;
            _badgeText.Text = _badgeLabel;
            var badgeRow = new StackPanel { Orientation = Orientation.Horizontal };
            badgeRow.Children.Add(_badgeDot);
            badgeRow.Children.Add(_badgeText);
            _badgeBtn.Content = badgeRow;
            _badgeBtn.Height = 20;
            _badgeBtn.Padding = new Thickness(8, 0, 8, 0);
            _badgeBtn.BorderThickness = new Thickness(0);
            _badgeBtn.Cursor = Cursors.Hand;
            _badgeBtn.Focusable = false;
            _badgeBtn.ToolTip = "Show problems";
            _badgeBtn.Click += delegate { ToggleOrSelectDockTab(1); };
            _ghostButtons.Add(_badgeBtn);
            left.Children.Add(_badgeBtn);

            _statusText.FontSize = 11.5;
            _statusText.Margin = new Thickness(8, 0, 0, 0);
            _statusText.TextTrimming = TextTrimming.CharacterEllipsis;
            _statusText.VerticalAlignment = VerticalAlignment.Center;
            left.Children.Add(_statusText);

            dock.Children.Add(left);
            _statusBar.Child = dock;
        }

        private void BuildQuickSwitcherOverlay()
        {
            _quickOverlay.Visibility = Visibility.Collapsed;
            _quickOverlay.MouseDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.Source == _quickOverlay)
                {
                    CloseQuickSwitcher();
                }
            };

            _quickCardBorder.Width = 600;
            _quickCardBorder.MaxHeight = 440;
            _quickCardBorder.CornerRadius = new CornerRadius(10);
            _quickCardBorder.BorderThickness = new Thickness(1);
            _quickCardBorder.Padding = new Thickness(8);
            _quickCardBorder.HorizontalAlignment = HorizontalAlignment.Center;
            _quickCardBorder.VerticalAlignment = VerticalAlignment.Top;
            _quickCardBorder.Margin = new Thickness(0, 56, 0, 0);
            _quickCardBorder.Effect = CreateSoftShadow();

            var grid = new Grid();
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            BuildInputBox(_quickInputBorder, _quickGlyph, _quickSearchInput, _quickPlaceholder, "Type a file, template or command", double.NaN, 13.5);
            _quickInputBorder.Height = 36;
            _quickInputBorder.Margin = new Thickness(0, 0, 0, 6);
            Grid.SetRow(_quickInputBorder, 0);
            grid.Children.Add(_quickInputBorder);

            _quickResultsList.BorderThickness = new Thickness(0);
            _quickResultsList.MaxHeight = 330;
            _quickResultsList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            ScrollViewer.SetHorizontalScrollBarVisibility(_quickResultsList, ScrollBarVisibility.Disabled);
            Grid.SetRow(_quickResultsList, 1);
            grid.Children.Add(_quickResultsList);

            _quickHintText.Text = "\u2191\u2193 to move   \u00B7   Enter to open   \u00B7   Esc to close";
            _quickHintText.FontSize = 11;
            _quickHintText.Margin = new Thickness(8, 8, 0, 2);
            Grid.SetRow(_quickHintText, 2);
            grid.Children.Add(_quickHintText);

            _quickCardBorder.Child = grid;
            _quickOverlay.Children.Add(_quickCardBorder);
        }

        private void BuildShortcutsOverlay()
        {
            _shortcutsOverlay.Visibility = Visibility.Collapsed;
            _shortcutsOverlay.MouseDown += delegate { CloseShortcutsOverlay(); };

            _shortcutsCard.Width = 460;
            _shortcutsCard.CornerRadius = new CornerRadius(10);
            _shortcutsCard.BorderThickness = new Thickness(1);
            _shortcutsCard.Padding = new Thickness(22, 18, 22, 18);
            _shortcutsCard.HorizontalAlignment = HorizontalAlignment.Center;
            _shortcutsCard.VerticalAlignment = VerticalAlignment.Center;
            _shortcutsCard.Focusable = true;
            _shortcutsCard.Effect = CreateSoftShadow();

            var stack = new StackPanel();
            _shortcutsTitle.Text = "Keyboard shortcuts";
            _shortcutsTitle.FontSize = 15;
            _shortcutsTitle.FontWeight = FontWeights.SemiBold;
            _shortcutsTitle.Margin = new Thickness(0, 0, 0, 12);
            stack.Children.Add(_shortcutsTitle);
            stack.Children.Add(_shortcutsList);
            _shortcutsCard.Child = stack;
            _shortcutsOverlay.Children.Add(_shortcutsCard);
        }

        private void BuildShortcutsList(UiPalette ui)
        {
            string[,] rows = new string[,]
            {
                { "Run", "F5" },
                { "Build .erab", "Ctrl+B" },
                { "Check for problems", "F7" },
                { "Search files, templates, commands", "Ctrl+P" },
                { "New file", "Ctrl+N" },
                { "Open file / folder", "Ctrl+O  /  Ctrl+Shift+O" },
                { "Save / Save as", "Ctrl+S  /  Ctrl+Shift+S" },
                { "Close tab", "Ctrl+W" },
                { "Find in file", "Ctrl+F" },
                { "Show / hide sidebar", "Ctrl+\\" },
                { "Show / hide output panel", "Ctrl+`" },
                { "Clear output", "Ctrl+L" },
                { "Zoom in / out / reset", "Ctrl+=  /  Ctrl+-  /  Ctrl+0" },
                { "Keyboard shortcuts", "F1" }
            };

            _shortcutsList.Children.Clear();
            for (int i = 0; i < rows.GetLength(0); i++)
            {
                var row = new DockPanel { Margin = new Thickness(0, 3, 0, 3), LastChildFill = true };
                var keys = new Border
                {
                    Background = ui.PillSurface,
                    BorderBrush = ui.Border,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(4),
                    Padding = new Thickness(6, 1, 6, 1),
                    Child = new TextBlock
                    {
                        Text = rows[i, 1],
                        FontFamily = new FontFamily(CodeFont),
                        FontSize = 11.5,
                        Foreground = ui.Text
                    }
                };
                DockPanel.SetDock(keys, Dock.Right);
                row.Children.Add(keys);
                row.Children.Add(new TextBlock
                {
                    Text = rows[i, 0],
                    Foreground = ui.Muted,
                    VerticalAlignment = VerticalAlignment.Center
                });
                _shortcutsList.Children.Add(row);
            }

            _shortcutsList.Children.Add(new TextBlock
            {
                Text = "Press Esc or click anywhere to close",
                FontSize = 11,
                Foreground = ui.Muted,
                Margin = new Thickness(0, 12, 0, 0)
            });
        }

        private void BuildEdkModulesPanel()
        {
            _edkModulesContainer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            _edkModulesContainer.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            _edkHeaderBorder.BorderThickness = new Thickness(0, 0, 0, 1);
            _edkHeaderBorder.Padding = new Thickness(16, 6, 16, 6);

            Grid headerGrid = CreateEdkRowGrid();
            AddEdkHeaderColumn(headerGrid, 0, "Module");
            AddEdkHeaderColumn(headerGrid, 1, "Version");
            AddEdkHeaderColumn(headerGrid, 2, "Files");
            AddEdkHeaderColumn(headerGrid, 3, "Access");

            _edkHeaderBorder.Child = headerGrid;
            Grid.SetRow(_edkHeaderBorder, 0);
            _edkModulesContainer.Children.Add(_edkHeaderBorder);

            _edkModulesList.BorderThickness = new Thickness(0);
            _edkModulesList.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            _edkModulesList.Padding = new Thickness(4);
            Grid.SetRow(_edkModulesList, 1);
            _edkModulesContainer.Children.Add(_edkModulesList);
        }

        private static Grid CreateEdkRowGrid()
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(160) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(90) });
            return g;
        }

        private void AddEdkHeaderColumn(Grid headerGrid, int col, string title)
        {
            var tb = new TextBlock
            {
                Text = title,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold
            };
            Grid.SetColumn(tb, col);
            headerGrid.Children.Add(tb);
            _edkHeaderTexts.Add(tb);
        }

        // =====================================================================
        // Menus
        // =====================================================================

        private void BuildMenus()
        {
            // File
            _fileMenuItem.Header = "_File";
            _fileMenuItem.Items.Add(CreateMenuAction("New File", "Ctrl+N", delegate { CreateNewUntitledFile(); }));
            _newFromTemplateMenuItem.Header = "New from Template";
            IList<StarterTemplate> templates = EnterpriseTemplates.GetAll();
            for (int i = 0; i < templates.Count; i++)
            {
                StarterTemplate tmpl = templates[i];
                string capturedId = tmpl.Id;
                MenuItem tmplItem = CreateMenuAction(tmpl.DisplayName, tmpl.SuggestedFileName, delegate { LoadTemplateById(capturedId); });
                if (!string.IsNullOrEmpty(tmpl.Description))
                {
                    tmplItem.ToolTip = tmpl.Description;
                }
                _newFromTemplateMenuItem.Items.Add(tmplItem);
            }
            _fileMenuItem.Items.Add(_newFromTemplateMenuItem);
            _fileMenuItem.Items.Add(new Separator());
            _fileMenuItem.Items.Add(CreateMenuAction("Open File...", "Ctrl+O", delegate { OpenFileDialogPrompt(); }));
            _fileMenuItem.Items.Add(CreateMenuAction("Open Folder...", "Ctrl+Shift+O", delegate { OpenWorkspaceFolderPrompt(); }));
            _recentFilesMenuItem.Header = "Open Recent";
            RebuildRecentFilesMenu(_recentFilesMenuItem);
            _fileMenuItem.Items.Add(_recentFilesMenuItem);
            _fileMenuItem.Items.Add(new Separator());
            _fileMenuItem.Items.Add(CreateMenuAction("Save", "Ctrl+S", delegate { SaveCurrentFile(); }));
            _fileMenuItem.Items.Add(CreateMenuAction("Save As...", "Ctrl+Shift+S", delegate { SaveAsPrompt(); }));
            _fileMenuItem.Items.Add(new Separator());
            _fileMenuItem.Items.Add(CreateMenuAction("Close Tab", "Ctrl+W", delegate { CloseActiveTab(); }));

            // Edit
            _editMenuItem.Header = "_Edit";
            _editMenuItem.Items.Add(CreateMenuAction("Undo", "Ctrl+Z", delegate { if (_editor.CanUndo) _editor.Undo(); }));
            _editMenuItem.Items.Add(CreateMenuAction("Redo", "Ctrl+Y", delegate { if (_editor.CanRedo) _editor.Redo(); }));
            _editMenuItem.Items.Add(new Separator());
            _editMenuItem.Items.Add(CreateMenuAction("Cut", "Ctrl+X", delegate { _editor.Cut(); }));
            _editMenuItem.Items.Add(CreateMenuAction("Copy", "Ctrl+C", delegate { _editor.Copy(); }));
            _editMenuItem.Items.Add(CreateMenuAction("Paste", "Ctrl+V", delegate { _editor.Paste(); }));
            _editMenuItem.Items.Add(CreateMenuAction("Select All", "Ctrl+A", delegate { _editor.SelectAll(); }));
            _editMenuItem.Items.Add(new Separator());
            _editMenuItem.Items.Add(CreateMenuAction("Find in File", "Ctrl+F", delegate { OpenFindBar(); }));

            // View
            _viewMenuItem.Header = "_View";
            _viewMenuItem.Items.Add(CreateMenuAction("Search...", "Ctrl+P", delegate { OpenQuickSwitcher(); }));
            _viewMenuItem.Items.Add(new Separator());
            _viewMenuItem.Items.Add(CreateMenuAction("Files", string.Empty, delegate { SelectSidebarPanel(SidebarPanelKind.Explorer); }));
            _viewMenuItem.Items.Add(CreateMenuAction("Outline", string.Empty, delegate { SelectSidebarPanel(SidebarPanelKind.Outline); }));
            _viewMenuItem.Items.Add(CreateMenuAction("EDK Library", string.Empty, delegate { SelectSidebarPanel(SidebarPanelKind.Edk); }));
            _viewMenuItem.Items.Add(CreateMenuAction("Starter Templates", string.Empty, delegate { SelectSidebarPanel(SidebarPanelKind.Templates); }));
            _viewMenuItem.Items.Add(CreateMenuAction("Show / Hide Sidebar", "Ctrl+\\", delegate { ToggleSidebar(); }));
            _viewMenuItem.Items.Add(CreateMenuAction("Show / Hide Output Panel", "Ctrl+`", delegate { ToggleDock(); }));
            _viewMenuItem.Items.Add(new Separator());
            _darkModeMenuItem.Header = "Dark Theme";
            _darkModeMenuItem.Click += delegate { SetColorMode(UiColorMode.Dark); };
            _lightModeMenuItem.Header = "Light Theme";
            _lightModeMenuItem.Click += delegate { SetColorMode(UiColorMode.Light); };
            _viewMenuItem.Items.Add(_darkModeMenuItem);
            _viewMenuItem.Items.Add(_lightModeMenuItem);
            var syntaxMenu = new MenuItem { Header = "Syntax Colors" };
            SyntaxThemeKind[] allThemes = ThemeManager.GetAllSyntaxThemes();
            for (int i = 0; i < allThemes.Length; i++)
            {
                SyntaxThemeKind capturedTheme = allThemes[i];
                MenuItem themeItem = CreateMenuAction(ThemeManager.GetDisplayName(capturedTheme), string.Empty, delegate { SetSyntaxTheme(capturedTheme); });
                themeItem.Tag = capturedTheme;
                _syntaxThemeMenuItems.Add(themeItem);
                syntaxMenu.Items.Add(themeItem);
            }
            _viewMenuItem.Items.Add(syntaxMenu);
            _viewMenuItem.Items.Add(new Separator());
            _viewMenuItem.Items.Add(CreateMenuAction("Zoom In", "Ctrl+=", delegate { IncreaseFontSize(); }));
            _viewMenuItem.Items.Add(CreateMenuAction("Zoom Out", "Ctrl+-", delegate { DecreaseFontSize(); }));
            _viewMenuItem.Items.Add(CreateMenuAction("Reset Zoom", "Ctrl+0", delegate { SetEditorFontSize(EditorHelper.DefaultFontSize); }));
            _wordWrapMenuItem.Header = "Word Wrap";
            _wordWrapMenuItem.Click += delegate { ToggleWordWrap(); };
            _viewMenuItem.Items.Add(_wordWrapMenuItem);

            // Run
            _runMenuItem.Header = "_Run";
            _runMenuItem.Items.Add(CreateMenuAction("Run", "F5", delegate { RunCurrentProgram(); }));
            _runMenuItem.Items.Add(CreateMenuAction("Build .erab", "Ctrl+B", delegate { BuildCurrentErab(); }));
            _runMenuItem.Items.Add(CreateMenuAction("Check for Problems", "F7", delegate { RunAnalyzeFromUser(); }));
            _runMenuItem.Items.Add(new Separator());
            _runMenuItem.Items.Add(CreateMenuAction("Show Bytecode", string.Empty, delegate { SelectDockTab(2); }));
            _runMenuItem.Items.Add(CreateMenuAction("Show EDK Modules", string.Empty, delegate { SelectDockTab(3); }));
            _runMenuItem.Items.Add(CreateMenuAction("Clear Output", "Ctrl+L", delegate { ClearConsole(); }));

            // Help
            _helpMenuItem.Header = "_Help";
            _helpMenuItem.Items.Add(CreateMenuAction("Keyboard Shortcuts", "F1", delegate { OpenShortcutsOverlay(); }));
            _helpMenuItem.Items.Add(new Separator());
            _helpMenuItem.Items.Add(CreateMenuAction("Open Sample: Core Arithmetic", string.Empty, delegate { LoadTemplateById("core_arithmetic"); }));
            _helpMenuItem.Items.Add(CreateMenuAction("Open Sample: EDK Showcase", string.Empty, delegate { LoadTemplateById("edk_showcase"); }));
            _helpMenuItem.Items.Add(new Separator());
            var about = new MenuItem { Header = "ERA UDE \u00B7 EDK " + EdkVersion, IsEnabled = false };
            _helpMenuItem.Items.Add(about);

            _menuBar.Items.Add(_fileMenuItem);
            _menuBar.Items.Add(_editMenuItem);
            _menuBar.Items.Add(_viewMenuItem);
            _menuBar.Items.Add(_runMenuItem);
            _menuBar.Items.Add(_helpMenuItem);
        }

        private MenuItem CreateMenuAction(string header, string gestureText, RoutedEventHandler onClick)
        {
            var item = new MenuItem { Header = header };
            if (!string.IsNullOrEmpty(gestureText))
            {
                item.InputGestureText = gestureText;
            }
            if (onClick != null)
            {
                item.Click += onClick;
            }
            return item;
        }

        private static void ApplyMenuTreeStyles(ItemCollection items, UiPalette ui)
        {
            if (items == null)
            {
                return;
            }
            Style menuItemStyle = ThemeManager.CreateMenuItemStyle(ui);
            ApplyMenuTreeStylesCore(items, menuItemStyle, ui);
        }

        private static void ApplyMenuTreeStylesCore(ItemCollection items, Style menuItemStyle, UiPalette ui)
        {
            for (int i = 0; i < items.Count; i++)
            {
                var mi = items[i] as MenuItem;
                if (mi != null)
                {
                    mi.ClearValue(Control.BackgroundProperty);
                    mi.ClearValue(Control.ForegroundProperty);
                    mi.Style = menuItemStyle;
                    mi.ItemContainerStyle = menuItemStyle;
                    ApplyControlSelectionColors(mi, ui);
                    if (mi.Items.Count > 0)
                    {
                        ApplyMenuTreeStylesCore(mi.Items, menuItemStyle, ui);
                    }
                }
            }
        }

        private void RecordRecentFilePath(string fullPath)
        {
            EnterpriseTemplates.RecordRecentFile(_recentFiles, fullPath, 10);
            RebuildRecentFilesMenu(_recentFilesMenuItem);
            ApplyMenuTreeStyles(_recentFilesMenuItem.Items, ThemeManager.GetUiPalette(_colorMode));
        }

        private void RebuildRecentFilesMenu(MenuItem targetMenu)
        {
            if (targetMenu == null)
            {
                return;
            }
            targetMenu.Items.Clear();
            if (_recentFiles.Count == 0)
            {
                targetMenu.Items.Add(new MenuItem { Header = "No recent files", IsEnabled = false });
                return;
            }

            for (int i = 0; i < _recentFiles.Count; i++)
            {
                string capturedPath = _recentFiles[i];
                string fileName = System.IO.Path.GetFileName(capturedPath);
                MenuItem item = CreateMenuAction(fileName, string.Empty, delegate
                {
                    if (File.Exists(capturedPath))
                    {
                        LoadFile(capturedPath, false);
                    }
                    else
                    {
                        SetStatusMessage("File not found: " + capturedPath);
                    }
                });
                item.ToolTip = capturedPath;
                targetMenu.Items.Add(item);
            }
        }

        // =====================================================================
        // Events
        // =====================================================================

        private void BindEvents()
        {
            _editor.TextChanged += OnEditorTextChanged;
            _editor.SelectionChanged += OnEditorSelectionChanged;
            _editor.PreviewKeyDown += OnEditorPreviewKeyDown;
            _editor.PreviewTextInput += OnEditorPreviewTextInput;
            _editorStageGrid.SizeChanged += delegate { UpdateActiveLineBand(); };
            _editor.Loaded += delegate
            {
                _editorScroll = FindVisualChild<ScrollViewer>(_editor);
                if (_editorScroll != null)
                {
                    _editorScroll.ScrollChanged += delegate(object s, ScrollChangedEventArgs e)
                    {
                        _lineNumberScroll.ScrollToVerticalOffset(e.VerticalOffset);
                        _highlightScroll.ScrollToVerticalOffset(e.VerticalOffset);
                        _highlightScroll.ScrollToHorizontalOffset(e.HorizontalOffset);
                        if (_wordWrapEnabled && e.ViewportWidth > 0)
                        {
                            _highlightBlock.Width = e.ViewportWidth;
                        }
                        UpdateActiveLineBand();
                    };
                }
                UpdateActiveLineBand();
            };

            SourceInitialized += delegate { NativeTitleBar.SetDarkMode(this, _colorMode == UiColorMode.Dark); };

            _bottomTabs.SelectionChanged += delegate(object sender, SelectionChangedEventArgs e)
            {
                if (e.Source == _bottomTabs)
                {
                    UpdateDockTabStyles();
                }
            };
            _fileTree.SelectedItemChanged += OnFileTreeSelected;
            _outlineList.SelectionChanged += OnOutlineSelected;
            _edkSidebarList.SelectionChanged += OnEdkSidebarSelected;
            _templatesSidebarList.SelectionChanged += OnTemplateSidebarSelected;
            _diagnosticsList.SelectionChanged += OnDiagnosticSelected;
            _edkModulesList.SelectionChanged += OnEdkModuleSelected;

            _findInput.TextChanged += delegate
            {
                UpdatePlaceholder(_findInput, _findPlaceholder);
                if (_suppressFindEvents)
                {
                    return;
                }
                UpdateFindMatchCountLabel(_findInput.Text);
                if (!string.IsNullOrEmpty(_findInput.Text))
                {
                    FindCore(_findInput.Text, true);
                    _findInput.Focus();
                }
            };
            _findInput.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    bool backward = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
                    FindCore(_findInput.Text, !backward);
                    _findInput.Focus();
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    CloseFindBar();
                }
            };

            _quickSearchInput.TextChanged += delegate
            {
                UpdatePlaceholder(_quickSearchInput, _quickPlaceholder);
                if (_suppressQuickEvents)
                {
                    return;
                }
                PopulateQuickSwitcherList(_quickSearchInput.Text);
            };
            _quickSearchInput.KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Down)
                {
                    e.Handled = true;
                    if (_quickResultsList.Items.Count > 0)
                    {
                        int next = Math.Min(_quickResultsList.Items.Count - 1, _quickResultsList.SelectedIndex + 1);
                        _quickResultsList.SelectedIndex = next;
                        _quickResultsList.ScrollIntoView(_quickResultsList.SelectedItem);
                    }
                }
                else if (e.Key == Key.Up)
                {
                    e.Handled = true;
                    if (_quickResultsList.Items.Count > 0)
                    {
                        int prev = Math.Max(0, _quickResultsList.SelectedIndex - 1);
                        _quickResultsList.SelectedIndex = prev;
                        _quickResultsList.ScrollIntoView(_quickResultsList.SelectedItem);
                    }
                }
                else if (e.Key == Key.Enter)
                {
                    e.Handled = true;
                    ExecuteSelectedQuickItem();
                }
                else if (e.Key == Key.Escape)
                {
                    e.Handled = true;
                    CloseQuickSwitcher();
                }
            };
            _quickResultsList.MouseUp += delegate(object sender, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Left)
                {
                    ExecuteSelectedQuickItem();
                }
            };

            KeyDown += OnWindowKeyDown;
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            ModifierKeys mods = Keyboard.Modifiers;
            bool none = mods == ModifierKeys.None;
            bool ctrlOnly = mods == ModifierKeys.Control;
            bool ctrlShift = mods == (ModifierKeys.Control | ModifierKeys.Shift);
            bool altOnly = mods == ModifierKeys.Alt;

            if (e.Key == Key.Escape)
            {
                if (_isShortcutsOpen)
                {
                    e.Handled = true;
                    CloseShortcutsOverlay();
                    return;
                }
                if (_isQuickSwitcherOpen)
                {
                    e.Handled = true;
                    CloseQuickSwitcher();
                    return;
                }
                if (_isFindBarOpen)
                {
                    e.Handled = true;
                    CloseFindBar();
                    return;
                }
            }

            if (e.Key == Key.F5 && none)
            {
                e.Handled = true;
                RunCurrentProgram();
            }
            else if (e.Key == Key.F7 && none)
            {
                e.Handled = true;
                RunAnalyzeFromUser();
            }
            else if (e.Key == Key.F1 && none)
            {
                e.Handled = true;
                if (_isShortcutsOpen)
                {
                    CloseShortcutsOverlay();
                }
                else
                {
                    OpenShortcutsOverlay();
                }
            }
            else if (e.Key == Key.O && ctrlShift)
            {
                e.Handled = true;
                OpenWorkspaceFolderPrompt();
            }
            else if (e.Key == Key.O && ctrlOnly)
            {
                e.Handled = true;
                OpenFileDialogPrompt();
            }
            else if (e.Key == Key.S && ctrlShift)
            {
                e.Handled = true;
                SaveAsPrompt();
            }
            else if (e.Key == Key.S && ctrlOnly)
            {
                e.Handled = true;
                SaveCurrentFile();
            }
            else if (e.Key == Key.N && ctrlOnly)
            {
                e.Handled = true;
                CreateNewUntitledFile();
            }
            else if (e.Key == Key.B && ctrlOnly)
            {
                e.Handled = true;
                BuildCurrentErab();
            }
            else if (e.Key == Key.W && ctrlOnly)
            {
                e.Handled = true;
                CloseActiveTab();
            }
            else if (e.Key == Key.L && ctrlOnly)
            {
                e.Handled = true;
                ClearConsole();
            }
            else if (e.Key == Key.F && ctrlOnly)
            {
                e.Handled = true;
                OpenFindBar();
            }
            else if (e.Key == Key.P && ctrlOnly)
            {
                e.Handled = true;
                if (_isQuickSwitcherOpen)
                {
                    CloseQuickSwitcher();
                }
                else
                {
                    OpenQuickSwitcher();
                }
            }
            else if ((e.Key == Key.OemPlus || e.Key == Key.Add) && ctrlOnly)
            {
                e.Handled = true;
                IncreaseFontSize();
            }
            else if ((e.Key == Key.OemMinus || e.Key == Key.Subtract) && ctrlOnly)
            {
                e.Handled = true;
                DecreaseFontSize();
            }
            else if ((e.Key == Key.D0 || e.Key == Key.NumPad0) && ctrlOnly)
            {
                e.Handled = true;
                SetEditorFontSize(EditorHelper.DefaultFontSize);
            }
            else if (e.Key == Key.OemPipe && ctrlOnly)
            {
                e.Handled = true;
                ToggleSidebar();
            }
            else if ((e.Key == Key.Oem3 && ctrlOnly) || (e.Key == Key.C && altOnly))
            {
                e.Handled = true;
                ToggleDock();
            }
        }

        private void OnEditorTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressTextEvents)
            {
                return;
            }
            bool wasDirty = _isDirty;
            _isDirty = true;
            if (_activeTab != null)
            {
                _activeTab.IsDirty = true;
                _activeTab.Content = _editor.Text ?? string.Empty;
            }
            if (!wasDirty)
            {
                UpdateFileHeader();
            }
            _lineNumbers.Text = EditorHelper.BuildLineNumbersText(_editor.Text);
            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();
            if (_isFindBarOpen)
            {
                UpdateFindMatchCountLabel(_findInput.Text);
            }
            _analyzeTimer.Stop();
            _analyzeTimer.Start();
        }

        private void OnEditorSelectionChanged(object sender, RoutedEventArgs e)
        {
            int line;
            int col;
            EditorHelper.GetLineColumn(_editor.Text, _editor.CaretIndex, out line, out col);
            _lastCursorLine = line;
            _lastCursorCol = col;
            if (_activeTab != null)
            {
                _activeTab.CaretIndex = _editor.CaretIndex;
            }
            UpdateStatusBarRight();
            UpdateActiveLineBand();
        }

        private void OnAnalyzeTimerTick(object sender, EventArgs e)
        {
            _analyzeTimer.Stop();
            RunAnalyze();
        }

        private void OnFileTreeSelected(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            var item = e.NewValue as TreeViewItem;
            if (item == null)
            {
                return;
            }

            var entry = item.Tag as WorkspaceEntry;
            if (entry == null || entry.IsDirectory || !File.Exists(entry.FullPath))
            {
                return;
            }

            if (string.Equals(System.IO.Path.GetExtension(entry.FullPath), ".erab", StringComparison.OrdinalIgnoreCase))
            {
                InspectErabFile(entry.FullPath);
                return;
            }

            LoadFile(entry.FullPath, entry.IsReadOnly);
        }

        private void OnOutlineSelected(object sender, SelectionChangedEventArgs e)
        {
            var item = _outlineList.SelectedItem as ListBoxItem;
            if (item == null)
            {
                return;
            }
            var sym = item.Tag as FunctionSymbolInfo;
            if (sym != null)
            {
                _activeSymbolName = sym.Name + "()";
                RebuildBreadcrumbUi();
                JumpToLocation(sym.Line, sym.Column);
            }
        }

        private void OnEdkSidebarSelected(object sender, SelectionChangedEventArgs e)
        {
            var item = _edkSidebarList.SelectedItem as ListBoxItem;
            if (item == null)
            {
                return;
            }
            OpenEdkModule(item.Tag as EdkModuleRowInfo);
        }

        private void OnTemplateSidebarSelected(object sender, SelectionChangedEventArgs e)
        {
            var item = _templatesSidebarList.SelectedItem as ListBoxItem;
            if (item == null)
            {
                return;
            }
            var tmpl = item.Tag as StarterTemplate;
            if (tmpl != null)
            {
                LoadTemplateById(tmpl.Id);
            }
            _templatesSidebarList.SelectedItem = null;
        }

        private void OnDiagnosticSelected(object sender, SelectionChangedEventArgs e)
        {
            var item = _diagnosticsList.SelectedItem as ListBoxItem;
            if (item == null)
            {
                return;
            }
            var diag = item.Tag as UdeDiagnostic;
            if (diag != null)
            {
                JumpToLocation(diag.Line, diag.Column);
            }
        }

        private void OnEdkModuleSelected(object sender, SelectionChangedEventArgs e)
        {
            var item = _edkModulesList.SelectedItem as ListBoxItem;
            if (item == null)
            {
                return;
            }
            OpenEdkModule(item.Tag as EdkModuleRowInfo);
        }

        private void OpenEdkModule(EdkModuleRowInfo info)
        {
            if (info == null || info.Entry == null || info.Entry.Children.Count == 0)
            {
                return;
            }
            WorkspaceEntry firstFile = info.Entry.Children[0];
            if (!firstFile.IsDirectory && File.Exists(firstFile.FullPath))
            {
                LoadFile(firstFile.FullPath, true);
            }
        }

        private void JumpToLocation(int line, int column)
        {
            int offset = EditorHelper.ComputeCharOffset(_editor.Text, line, column);
            _editor.Focus();
            _editor.CaretIndex = offset;
            _editor.ScrollToLine(Math.Max(0, line - 1));
        }

        // =====================================================================
        // Sidebar + bottom panel state
        // =====================================================================

        private void HandleRailPanelClick(SidebarPanelKind panel)
        {
            if (_isSidebarOpen && _activeSidebarPanel == panel)
            {
                SetSidebarOpen(false);
                return;
            }
            _activeSidebarPanel = panel;
            _isSidebarOpen = true;
            ApplySidebarState();
        }

        private void ApplySidebarState()
        {
            if (_isSidebarOpen)
            {
                _sidebarCol.MinWidth = 180;
                _sidebarCol.MaxWidth = 520;
                _sidebarCol.Width = new GridLength(_sidebarWidth);
                _sidebarBorder.Visibility = Visibility.Visible;
                _vSplit.Visibility = Visibility.Visible;
            }
            else
            {
                if (_sidebarCol.ActualWidth > 0)
                {
                    _sidebarWidth = _sidebarCol.ActualWidth;
                }
                _sidebarCol.MinWidth = 0;
                _sidebarCol.Width = new GridLength(0);
                _sidebarBorder.Visibility = Visibility.Collapsed;
                _vSplit.Visibility = Visibility.Collapsed;
            }

            _fileTree.Visibility = _activeSidebarPanel == SidebarPanelKind.Explorer ? Visibility.Visible : Visibility.Collapsed;
            _outlineList.Visibility = _activeSidebarPanel == SidebarPanelKind.Outline ? Visibility.Visible : Visibility.Collapsed;
            _edkSidebarList.Visibility = _activeSidebarPanel == SidebarPanelKind.Edk ? Visibility.Visible : Visibility.Collapsed;
            _templatesSidebarList.Visibility = _activeSidebarPanel == SidebarPanelKind.Templates ? Visibility.Visible : Visibility.Collapsed;

            _sidebarOpenFolderBtn.Visibility = _activeSidebarPanel == SidebarPanelKind.Explorer ? Visibility.Visible : Visibility.Collapsed;
            bool showRefresh = _activeSidebarPanel == SidebarPanelKind.Explorer || _activeSidebarPanel == SidebarPanelKind.Edk;
            _sidebarRefreshBtn.Visibility = showRefresh ? Visibility.Visible : Visibility.Collapsed;

            switch (_activeSidebarPanel)
            {
                case SidebarPanelKind.Outline:
                    _sidebarHeaderText.Text = "Outline";
                    break;
                case SidebarPanelKind.Edk:
                    _sidebarHeaderText.Text = "EDK " + EdkVersion + " (read-only)";
                    break;
                case SidebarPanelKind.Templates:
                    _sidebarHeaderText.Text = "Start from a template";
                    break;
                case SidebarPanelKind.Explorer:
                default:
                    _sidebarHeaderText.Text = "Files";
                    break;
            }

            ApplyRailButtonThemes(ThemeManager.GetUiPalette(_colorMode));
        }

        private void ApplyDockState()
        {
            if (_isDockOpen)
            {
                _dockRow.MinHeight = 110;
                _dockRow.Height = new GridLength(_dockHeight);
                _hSplit.Visibility = Visibility.Visible;
                _dockBorder.Visibility = Visibility.Visible;
            }
            else
            {
                if (_dockRow.ActualHeight > 0)
                {
                    _dockHeight = _dockRow.ActualHeight;
                }
                _dockRow.MinHeight = 0;
                _dockRow.Height = GridLength.Auto;
                _hSplit.Visibility = Visibility.Collapsed;
                _dockBorder.Visibility = Visibility.Collapsed;
            }
            ApplyRailButtonThemes(ThemeManager.GetUiPalette(_colorMode));
        }

        private void ToggleOrSelectDockTab(int tabIndex)
        {
            if (_isDockOpen && _bottomTabs.SelectedIndex == tabIndex)
            {
                SetDockOpen(false);
                return;
            }
            SelectDockTab(tabIndex);
        }

        private void ApplyRailButtonThemes(UiPalette ui)
        {
            Style railStyle = ThemeManager.CreateRailButtonStyle(ui);
            StyleRailButton(_railExplorerBtn, railStyle, ui, _isSidebarOpen && _activeSidebarPanel == SidebarPanelKind.Explorer);
            StyleRailButton(_railOutlineBtn, railStyle, ui, _isSidebarOpen && _activeSidebarPanel == SidebarPanelKind.Outline);
            StyleRailButton(_railEdkBtn, railStyle, ui, _isSidebarOpen && _activeSidebarPanel == SidebarPanelKind.Edk);
            StyleRailButton(_railTemplatesBtn, railStyle, ui, _isSidebarOpen && _activeSidebarPanel == SidebarPanelKind.Templates);
            StyleRailButton(_railDockBtn, railStyle, ui, _isDockOpen);
            StyleRailButton(_railShortcutsBtn, railStyle, ui, false);
        }

        private static void StyleRailButton(Button btn, Style railStyle, UiPalette ui, bool isActive)
        {
            btn.Style = railStyle;
            btn.Width = 46;
            btn.Height = 46;
            btn.Background = isActive ? ui.AccentSoft : Brushes.Transparent;
            btn.Foreground = isActive ? ui.Accent : ui.Muted;
            btn.BorderBrush = Brushes.Transparent;
            btn.BorderThickness = new Thickness(0);
        }

        // =====================================================================
        // Sidebar content
        // =====================================================================

        private void RefreshWorkspaceTree()
        {
            try
            {
                UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
                ProjectTreeHelper.PopulateTree(_fileTree, _workspaceRoot, ui);
                _fileTree.Background = Brushes.Transparent;
                RefreshEdkModules();
            }
            catch (Exception ex)
            {
                SetStatusMessage("Could not read folder: " + ex.Message);
            }
        }

        private void RefreshEdkModules()
        {
            _discoveredEdkModules.Clear();
            WorkspaceEntry edkRoot = EraWorkspaceService.ScanExternalEdk(_workspaceRoot);
            if (edkRoot != null && edkRoot.Children.Count > 0)
            {
                WorkspaceEntry sdkNode = edkRoot.Children[0];
                for (int i = 0; i < sdkNode.Children.Count; i++)
                {
                    WorkspaceEntry mod = sdkNode.Children[i];
                    var fileNames = new List<string>(mod.Children.Count);
                    for (int f = 0; f < mod.Children.Count; f++)
                    {
                        fileNames.Add(System.IO.Path.GetFileNameWithoutExtension(mod.Children[f].Name));
                    }
                    _discoveredEdkModules.Add(new EdkModuleRowInfo
                    {
                        ModuleName = mod.Name,
                        Version = EdkVersion,
                        FilesSummary = string.Join(", ", fileNames.ToArray()),
                        Entry = mod
                    });
                }
            }
            _edkModulesTab.Header = _discoveredEdkModules.Count > 0
                ? string.Format(CultureInfo.InvariantCulture, "EDK modules ({0})", _discoveredEdkModules.Count)
                : "EDK modules";
            RebuildEdkModulesUi();
            RebuildEdkSidebarUi();
        }

        private void RebuildEdkModulesUi()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            _edkModulesList.Items.Clear();
            if (_discoveredEdkModules.Count == 0)
            {
                _edkModulesList.Items.Add(CreateEmptyStateItem("No EDK modules found. Set ERA_EDK_DIR or open a folder that contains edk/.", ui));
                return;
            }

            for (int i = 0; i < _discoveredEdkModules.Count; i++)
            {
                EdkModuleRowInfo info = _discoveredEdkModules[i];
                Grid rowGrid = CreateEdkRowGrid();

                var modText = new TextBlock { Text = info.ModuleName, Foreground = syn.Type, FontFamily = new FontFamily(CodeFont), FontWeight = FontWeights.SemiBold };
                Grid.SetColumn(modText, 0);
                rowGrid.Children.Add(modText);

                var verText = new TextBlock { Text = info.Version, Foreground = ui.Muted };
                Grid.SetColumn(verText, 1);
                rowGrid.Children.Add(verText);

                var filesText = new TextBlock { Text = info.FilesSummary, Foreground = ui.Text, TextTrimming = TextTrimming.CharacterEllipsis };
                Grid.SetColumn(filesText, 2);
                rowGrid.Children.Add(filesText);

                var accessText = new TextBlock { Text = "Read-only", Foreground = ui.Muted };
                Grid.SetColumn(accessText, 3);
                rowGrid.Children.Add(accessText);

                _edkModulesList.Items.Add(new ListBoxItem
                {
                    Content = rowGrid,
                    Tag = info,
                    Style = _listItemStyle,
                    Padding = new Thickness(12, 5, 12, 5),
                    Cursor = Cursors.Hand
                });
            }
        }

        private void RebuildEdkSidebarUi()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            _edkSidebarList.Items.Clear();
            if (_discoveredEdkModules.Count == 0)
            {
                _edkSidebarList.Items.Add(CreateEmptyStateItem("No EDK modules found.", ui));
                return;
            }

            for (int i = 0; i < _discoveredEdkModules.Count; i++)
            {
                EdkModuleRowInfo info = _discoveredEdkModules[i];
                var stack = new StackPanel();
                var topRow = new DockPanel();
                TextBlock lockGlyph = CreateGlyph(GlyphLock, 11);
                lockGlyph.Foreground = ui.Muted;
                lockGlyph.ToolTip = "Read-only library module";
                DockPanel.SetDock(lockGlyph, Dock.Right);
                topRow.Children.Add(lockGlyph);
                topRow.Children.Add(new TextBlock
                {
                    Text = info.ModuleName,
                    FontFamily = new FontFamily(CodeFont),
                    FontSize = 12.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = syn.Type
                });
                stack.Children.Add(topRow);
                stack.Children.Add(new TextBlock
                {
                    Text = string.IsNullOrEmpty(info.FilesSummary) ? "EDK module" : info.FilesSummary,
                    FontSize = 11.5,
                    Foreground = ui.Muted,
                    TextWrapping = TextWrapping.Wrap,
                    Margin = new Thickness(0, 2, 0, 0)
                });

                _edkSidebarList.Items.Add(new ListBoxItem
                {
                    Content = stack,
                    Tag = info,
                    Style = _listItemStyle,
                    Padding = new Thickness(10, 7, 10, 7),
                    Cursor = Cursors.Hand
                });
            }
        }

        private void RebuildTemplatesSidebarUi()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            _templatesSidebarList.Items.Clear();
            IList<StarterTemplate> templates = EnterpriseTemplates.GetAll();
            for (int i = 0; i < templates.Count; i++)
            {
                StarterTemplate tmpl = templates[i];
                var stack = new StackPanel();
                var topRow = new DockPanel();
                var category = new TextBlock
                {
                    Text = tmpl.Category,
                    FontSize = 11,
                    Foreground = ui.Muted,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(8, 0, 0, 0)
                };
                DockPanel.SetDock(category, Dock.Right);
                topRow.Children.Add(category);
                topRow.Children.Add(new TextBlock
                {
                    Text = tmpl.DisplayName,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = ui.Text,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                stack.Children.Add(topRow);
                stack.Children.Add(new TextBlock
                {
                    Text = tmpl.SuggestedFileName,
                    FontFamily = new FontFamily(CodeFont),
                    FontSize = 11.5,
                    Foreground = syn.Function,
                    Margin = new Thickness(0, 2, 0, 0)
                });
                if (!string.IsNullOrEmpty(tmpl.Description))
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = tmpl.Description,
                        FontSize = 11.5,
                        Foreground = ui.Muted,
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                }

                _templatesSidebarList.Items.Add(new ListBoxItem
                {
                    Content = stack,
                    Tag = tmpl,
                    Style = _listItemStyle,
                    Padding = new Thickness(10, 7, 10, 7),
                    Cursor = Cursors.Hand,
                    ToolTip = "Open " + tmpl.SuggestedFileName + " in a new tab"
                });
            }
        }

        private void RebuildOutlineItemsTheme(SyntaxPalette syn, UiPalette ui)
        {
            for (int i = 0; i < _outlineList.Items.Count; i++)
            {
                var item = _outlineList.Items[i] as ListBoxItem;
                var sym = item != null ? item.Tag as FunctionSymbolInfo : null;
                if (item != null && sym != null)
                {
                    item.Content = CreateOutlineRow(sym, syn, ui);
                }
            }
        }

        private static FrameworkElement CreateOutlineRow(FunctionSymbolInfo sym, SyntaxPalette syn, UiPalette ui)
        {
            var row = new DockPanel { LastChildFill = true };
            var lineText = new TextBlock
            {
                Text = sym.Line.ToString(CultureInfo.InvariantCulture),
                Foreground = ui.Muted,
                FontSize = 11,
                Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            DockPanel.SetDock(lineText, Dock.Right);
            row.Children.Add(lineText);
            row.Children.Add(new TextBlock
            {
                Text = sym.Signature,
                Foreground = syn.Function,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            });
            return row;
        }

        private ListBoxItem CreateEmptyStateItem(string message, UiPalette ui)
        {
            return new ListBoxItem
            {
                Content = new TextBlock
                {
                    Text = message,
                    Foreground = ui.Muted,
                    TextWrapping = TextWrapping.Wrap,
                    FontFamily = new FontFamily("Segoe UI"),
                    FontSize = 12
                },
                Style = _listItemStyle,
                IsEnabled = false,
                Padding = new Thickness(10, 8, 10, 8)
            };
        }

        // =====================================================================
        // Files + tabs
        // =====================================================================

        private void LoadSampleSnippet()
        {
            if (!LoadTemplateById("core_arithmetic"))
            {
                OpenOrActivateTab("template://core_arithmetic", null, "sample.era", EditorHelper.DefaultSampleCode, false, true);
            }
        }

        private void OpenWorkspaceFolderPrompt()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Open ERA folder",
                InitialDirectory = Directory.Exists(_workspaceRoot) ? _workspaceRoot : Environment.CurrentDirectory,
                ValidateNames = false,
                CheckFileExists = false,
                CheckPathExists = true,
                FileName = "Select this folder"
            };
            bool? ok = dlg.ShowDialog(this);
            if (ok == true && !string.IsNullOrEmpty(dlg.FileName))
            {
                string chosenDir = System.IO.Path.GetDirectoryName(dlg.FileName);
                if (!string.IsNullOrEmpty(chosenDir) && Directory.Exists(chosenDir))
                {
                    SetWorkspaceFolder(chosenDir);
                }
            }
        }

        private void OpenFileDialogPrompt()
        {
            var dlg = new OpenFileDialog
            {
                InitialDirectory = Directory.Exists(_workspaceRoot) ? _workspaceRoot : Environment.CurrentDirectory,
                Filter = "ERA files (*.era;*.erab)|*.era;*.erab|All files (*.*)|*.*"
            };
            bool? ok = dlg.ShowDialog(this);
            if (ok == true)
            {
                if (string.Equals(System.IO.Path.GetExtension(dlg.FileName), ".erab", StringComparison.OrdinalIgnoreCase))
                {
                    InspectErabFile(dlg.FileName);
                }
                else
                {
                    LoadFile(dlg.FileName, false);
                }
            }
        }

        private void LoadFile(string path, bool isReadOnly)
        {
            try
            {
                string fullPath = System.IO.Path.GetFullPath(path);
                string content = File.ReadAllText(fullPath, Encoding.UTF8);
                string title = System.IO.Path.GetFileName(fullPath);
                OpenOrActivateTab(fullPath, fullPath, title, content, isReadOnly, false);
                if (isReadOnly)
                {
                    SetStatusMessage("Opened " + title + " (read-only EDK file)");
                }
                else
                {
                    RecordRecentFilePath(fullPath);
                    SetStatusMessage("Opened " + title);
                }
            }
            catch (Exception ex)
            {
                _consoleBox.Text = "Could not open file: " + ex.Message;
                SelectDockTab(0);
            }
        }

        private void OpenOrActivateTab(string key, string filePath, string title, string content, bool isReadOnly, bool resetExistingContent)
        {
            SaveActiveTabState();

            OpenEditorTab existing = FindTabByKey(key);
            if (existing == null)
            {
                existing = new OpenEditorTab
                {
                    Key = key,
                    FilePath = filePath,
                    Title = title,
                    Content = content ?? string.Empty,
                    IsDirty = false,
                    IsReadOnly = isReadOnly,
                    CaretIndex = 0
                };
                _openTabs.Add(existing);
            }
            else if (resetExistingContent || !existing.IsDirty)
            {
                existing.FilePath = filePath;
                existing.Title = title;
                existing.Content = content ?? string.Empty;
                existing.IsReadOnly = isReadOnly;
                existing.IsDirty = false;
            }

            ActivateTab(existing);
        }

        private void ActivateTab(OpenEditorTab tab)
        {
            if (tab == null)
            {
                return;
            }

            if (_activeTab != null && _activeTab != tab)
            {
                SaveActiveTabState();
            }

            _activeTab = tab;
            _currentFilePath = tab.FilePath;
            _isReadOnlyFile = tab.IsReadOnly;
            _isDirty = tab.IsDirty;
            _editor.IsReadOnly = tab.IsReadOnly;
            SetEditorText(tab.Content);

            int safeCaret = Math.Max(0, Math.Min(tab.CaretIndex, _editor.Text.Length));
            _editor.CaretIndex = safeCaret;
            EditorHelper.GetLineColumn(_editor.Text, safeCaret, out _lastCursorLine, out _lastCursorCol);
            UpdateStatusBarRight();
            UpdateActiveLineBand();

            UpdateFileHeader();
            RunAnalyze();
        }

        private void CloseActiveTab()
        {
            if (_activeTab != null)
            {
                CloseTab(_activeTab);
            }
        }

        private void CloseTab(OpenEditorTab tab)
        {
            if (tab == null || _openTabs.Count <= 1)
            {
                return;
            }
            int idx = _openTabs.IndexOf(tab);
            if (idx < 0)
            {
                return;
            }
            _openTabs.RemoveAt(idx);
            if (_activeTab == tab)
            {
                int nextIdx = idx < _openTabs.Count ? idx : (_openTabs.Count - 1);
                _activeTab = null;
                ActivateTab(_openTabs[nextIdx]);
            }
            else
            {
                RebuildOpenTabsUi();
            }
        }

        private void SaveActiveTabState()
        {
            if (_activeTab == null)
            {
                return;
            }
            _activeTab.Content = _editor.Text ?? string.Empty;
            _activeTab.IsDirty = _isDirty;
            _activeTab.CaretIndex = _editor.CaretIndex;
        }

        private OpenEditorTab FindTabByKey(string key)
        {
            for (int i = 0; i < _openTabs.Count; i++)
            {
                if (string.Equals(_openTabs[i].Key, key, StringComparison.OrdinalIgnoreCase))
                {
                    return _openTabs[i];
                }
            }
            return null;
        }

        private void RebuildOpenTabsUi()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            _openTabsPanel.Children.Clear();

            for (int i = 0; i < _openTabs.Count; i++)
            {
                OpenEditorTab tab = _openTabs[i];
                bool isActive = (tab == _activeTab);

                var tabBorder = new Border
                {
                    Background = isActive ? ui.Editor : Brushes.Transparent,
                    BorderBrush = isActive ? ui.Accent : Brushes.Transparent,
                    BorderThickness = new Thickness(0, 0, 0, 2),
                    Padding = new Thickness(14, 0, (_openTabs.Count > 1 ? 6 : 14), 0),
                    Cursor = Cursors.Hand,
                    ToolTip = string.IsNullOrEmpty(tab.FilePath) ? tab.Title : tab.FilePath
                };

                var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

                if (tab.IsReadOnly)
                {
                    TextBlock lockGlyph = CreateGlyph(GlyphLock, 11);
                    lockGlyph.Foreground = ui.Muted;
                    lockGlyph.Margin = new Thickness(0, 0, 6, 0);
                    row.Children.Add(lockGlyph);
                }

                row.Children.Add(new TextBlock
                {
                    Text = tab.Title,
                    FontSize = 12.5,
                    Foreground = isActive ? ui.Text : ui.Muted,
                    VerticalAlignment = VerticalAlignment.Center
                });

                if (tab.IsDirty)
                {
                    row.Children.Add(new Ellipse
                    {
                        Width = 7,
                        Height = 7,
                        Fill = ui.Orange,
                        Margin = new Thickness(8, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center,
                        ToolTip = "Unsaved changes"
                    });
                }

                OpenEditorTab capturedTab = tab;
                if (_openTabs.Count > 1)
                {
                    var closeBtn = new Button
                    {
                        Content = CreateGlyph(GlyphClose, 9),
                        Style = _ghostStyle,
                        Background = Brushes.Transparent,
                        Foreground = ui.Muted,
                        BorderThickness = new Thickness(0),
                        Width = 20,
                        Height = 20,
                        Padding = new Thickness(0),
                        Margin = new Thickness(6, 0, 0, 0),
                        Cursor = Cursors.Hand,
                        Opacity = isActive ? 1.0 : 0.6,
                        ToolTip = "Close (Ctrl+W)"
                    };
                    closeBtn.Click += delegate { CloseTab(capturedTab); };
                    row.Children.Add(closeBtn);
                }

                tabBorder.Child = row;
                tabBorder.MouseLeftButtonUp += delegate { if (_activeTab != capturedTab) ActivateTab(capturedTab); };
                tabBorder.MouseUp += delegate(object sender, MouseButtonEventArgs e)
                {
                    if (e.ChangedButton == MouseButton.Middle)
                    {
                        CloseTab(capturedTab);
                    }
                };
                if (!isActive)
                {
                    Border capturedBorder = tabBorder;
                    tabBorder.MouseEnter += delegate { capturedBorder.Background = ui.PanelHover; };
                    tabBorder.MouseLeave += delegate { capturedBorder.Background = Brushes.Transparent; };
                }

                var separator = new Border { Width = 1, Background = ui.Border, Margin = new Thickness(0, 8, 0, 8) };
                _openTabsPanel.Children.Add(tabBorder);
                if (!isActive && (i + 1 >= _openTabs.Count || _openTabs[i + 1] != _activeTab))
                {
                    _openTabsPanel.Children.Add(separator);
                }
            }
        }

        private void RebuildBreadcrumbUi()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            _breadcrumbPanel.Children.Clear();
            List<string> segments = EditorHelper.BuildBreadcrumbSegments(_workspaceRoot, _currentFilePath, _isReadOnlyFile, _activeSymbolName);
            if (string.IsNullOrEmpty(_currentFilePath) && _activeTab != null && !string.IsNullOrEmpty(_activeTab.Title))
            {
                for (int s = 0; s < segments.Count; s++)
                {
                    if (string.Equals(segments[s], "<untitled.era>", StringComparison.Ordinal))
                    {
                        segments[s] = _activeTab.Title;
                        break;
                    }
                }
            }
            _breadcrumbPlainText = string.Join(" > ", segments.ToArray());

            for (int i = 0; i < segments.Count; i++)
            {
                if (i > 0)
                {
                    _breadcrumbPanel.Children.Add(new TextBlock
                    {
                        Text = "  \u203A  ",
                        FontSize = 12,
                        Foreground = ui.Muted,
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }

                bool isSymbolSegment = !string.IsNullOrEmpty(_activeSymbolName) && i == segments.Count - 1;
                bool isFileSegment = (!string.IsNullOrEmpty(_activeSymbolName) && i == segments.Count - 2) ||
                                     (string.IsNullOrEmpty(_activeSymbolName) && i == segments.Count - 1);

                Brush segBrush = ui.Muted;
                if (isSymbolSegment)
                {
                    segBrush = syn.Function;
                }
                else if (isFileSegment)
                {
                    segBrush = ui.Text;
                }

                _breadcrumbPanel.Children.Add(new TextBlock
                {
                    Text = segments[i],
                    FontSize = 12,
                    Foreground = segBrush,
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
        }

        private bool SaveCurrentFile()
        {
            if (_isReadOnlyFile)
            {
                SetStatusMessage("EDK library files are read-only. Use Save As to keep a copy.");
                return false;
            }
            if (string.IsNullOrEmpty(_currentFilePath))
            {
                return SaveAsPrompt();
            }
            return SaveFileToPath(_currentFilePath);
        }

        private bool SaveAsPrompt()
        {
            string defaultName = "program.era";
            if (!string.IsNullOrEmpty(_currentFilePath))
            {
                defaultName = System.IO.Path.GetFileName(_currentFilePath);
            }
            else if (_activeTab != null && !string.IsNullOrEmpty(_activeTab.Title) && !_activeTab.Title.StartsWith("<", StringComparison.Ordinal))
            {
                defaultName = _activeTab.Title;
            }

            string initialDir = Directory.Exists(_workspaceRoot) ? _workspaceRoot : Environment.CurrentDirectory;
            if (!string.IsNullOrEmpty(_currentFilePath) && !_isReadOnlyFile)
            {
                string parent = System.IO.Path.GetDirectoryName(_currentFilePath);
                if (!string.IsNullOrEmpty(parent) && Directory.Exists(parent))
                {
                    initialDir = parent;
                }
            }

            var dlg = new SaveFileDialog
            {
                Title = "Save ERA file as",
                InitialDirectory = initialDir,
                Filter = "ERA source (*.era)|*.era|All files (*.*)|*.*",
                FileName = defaultName
            };
            if (dlg.ShowDialog(this) != true || string.IsNullOrEmpty(dlg.FileName))
            {
                return false;
            }
            return SaveFileToPath(dlg.FileName);
        }

        // =====================================================================
        // Check / Build / Run
        // =====================================================================

        private void InspectErabFile(string erabPath)
        {
            try
            {
                _bytecodeBox.Text = ErabDisassembler.DisassembleFile(erabPath);
                SelectDockTab(2);
                SetStatusMessage("Showing bytecode of " + System.IO.Path.GetFileName(erabPath));
            }
            catch (Exception ex)
            {
                _consoleBox.Text = "Could not read .erab: " + ex.Message;
                SelectDockTab(0);
            }
        }

        private void RunAnalyzeFromUser()
        {
            AnalyzeResult res = RunAnalyze();
            if (res.Diagnostics.Count > 0)
            {
                SelectDockTab(1);
            }
            SetStatusMessage(res.Success ? "Check passed" : "Check found problems");
        }

        private AnalyzeResult RunAnalyze()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);

            string targetPath = string.IsNullOrEmpty(_currentFilePath) ? "<untitled.era>" : _currentFilePath;
            AnalyzeResult res = EraWorkspaceService.Analyze(targetPath, _editor.Text);

            _outlineList.Items.Clear();
            _activeSymbolName = res.Symbols.Count > 0 ? (res.Symbols[0].Name + "()") : string.Empty;
            for (int i = 0; i < res.Symbols.Count; i++)
            {
                FunctionSymbolInfo sym = res.Symbols[i];
                _outlineList.Items.Add(new ListBoxItem
                {
                    Content = CreateOutlineRow(sym, syn, ui),
                    Tag = sym,
                    Style = _listItemStyle,
                    Cursor = Cursors.Hand,
                    ToolTip = string.Format(CultureInfo.InvariantCulture, "Go to line {0}", sym.Line)
                });
            }
            if (res.Symbols.Count == 0)
            {
                _outlineList.Items.Add(CreateEmptyStateItem("No functions in this file yet.", ui));
            }

            RebuildDiagnosticsList(res.Diagnostics, ui);

            if (_isReadOnlyFile)
            {
                if (res.Success)
                {
                    _bytecodeBox.Text = res.Disassembly;
                }
                SetStatusBadge(StatusBadgeKind.ReaderMode, "Read-only");
            }
            else if (res.Success)
            {
                _bytecodeBox.Text = res.Disassembly;
                SetStatusBadge(StatusBadgeKind.Pass, "No problems");
            }
            else
            {
                SetStatusBadge(StatusBadgeKind.Error, FormatProblemCount(res.Diagnostics.Count));
            }

            // Open the panel when problems first appear, but never fight a user who closed it.
            if (res.Diagnostics.Count > 0 && _lastDiagnosticCount == 0)
            {
                SelectDockTab(1);
            }
            _lastDiagnosticCount = res.Diagnostics.Count;

            RebuildBreadcrumbUi();
            return res;
        }

        private void RebuildDiagnosticsList(IList<UdeDiagnostic> diagnostics, UiPalette ui)
        {
            _diagnosticsList.Items.Clear();
            for (int i = 0; i < diagnostics.Count; i++)
            {
                UdeDiagnostic diag = diagnostics[i];
                var row = new DockPanel { LastChildFill = true };

                TextBlock icon = CreateGlyph(GlyphError, 12);
                icon.Foreground = ui.Error;
                icon.Margin = new Thickness(0, 1, 10, 0);
                icon.VerticalAlignment = VerticalAlignment.Top;
                DockPanel.SetDock(icon, Dock.Left);
                row.Children.Add(icon);

                var location = new TextBlock
                {
                    Text = string.Format(CultureInfo.InvariantCulture, "{0}  \u00B7  Ln {1}, Col {2}", diag.Phase, diag.Line, diag.Column),
                    Foreground = ui.Muted,
                    FontSize = 11.5,
                    Margin = new Thickness(12, 0, 0, 0),
                    VerticalAlignment = VerticalAlignment.Top
                };
                DockPanel.SetDock(location, Dock.Right);
                row.Children.Add(location);

                row.Children.Add(new TextBlock
                {
                    Text = diag.Message,
                    Foreground = ui.Text,
                    TextWrapping = TextWrapping.Wrap
                });

                _diagnosticsList.Items.Add(new ListBoxItem
                {
                    Content = row,
                    Tag = diag,
                    Style = _listItemStyle,
                    Padding = new Thickness(12, 5, 12, 5),
                    Cursor = Cursors.Hand,
                    ToolTip = "Go to the problem"
                });
            }

            if (diagnostics.Count == 0)
            {
                _diagnosticsList.Items.Add(CreateEmptyStateItem("No problems in this file.", ui));
            }

            _diagnosticsTab.Header = diagnostics.Count > 0
                ? string.Format(CultureInfo.InvariantCulture, "Problems ({0})", diagnostics.Count)
                : "Problems";
        }

        private static string FormatProblemCount(int count)
        {
            return count == 1 ? "1 problem" : string.Format(CultureInfo.InvariantCulture, "{0} problems", count);
        }

        private void BuildCurrentErab()
        {
            string targetPath = string.IsNullOrEmpty(_currentFilePath) ? "<untitled.era>" : _currentFilePath;
            string outErab = ResolveOutputErabPath();
            RunResult res = EraWorkspaceService.CompileAndWrite(targetPath, _editor.Text, outErab);
            ApplyRunResult(res, false);
        }

        private void RunCurrentProgram()
        {
            string targetPath = string.IsNullOrEmpty(_currentFilePath) ? "<untitled.era>" : _currentFilePath;
            string outErab = ResolveOutputErabPath();
            RunResult res = EraWorkspaceService.CompileAndRun(targetPath, _editor.Text, outErab);
            ApplyRunResult(res, true);
        }

        private void ApplyRunResult(RunResult res, bool executed)
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            if (res.Success)
            {
                _bytecodeBox.Text = res.Disassembly;
                RebuildDiagnosticsList(new List<UdeDiagnostic>(), ui);
                _lastDiagnosticCount = 0;
                var sb = new StringBuilder();
                if (executed)
                {
                    sb.Append(res.Stdout);
                    if (!res.Stdout.EndsWith("\n", StringComparison.Ordinal))
                    {
                        sb.AppendLine();
                    }
                    sb.AppendLine();
                    sb.AppendFormat(
                        CultureInfo.InvariantCulture,
                        "[era] exited with code 0 ({0} bytes .erab, {1} ms)",
                        res.BytecodeSize,
                        res.ElapsedMs);
                }
                else
                {
                    sb.AppendFormat(
                        CultureInfo.InvariantCulture,
                        "[erac] wrote {0} ({1} bytes, {2} ms)",
                        res.OutputErabPath,
                        res.BytecodeSize,
                        res.ElapsedMs);
                }
                _consoleBox.Text = sb.ToString();
                SelectDockTab(0);
                if (_isReadOnlyFile)
                {
                    SetStatusBadge(StatusBadgeKind.ReaderMode, "Read-only");
                }
                else
                {
                    SetStatusBadge(StatusBadgeKind.Pass, executed ? "Run succeeded" : "Build succeeded");
                }
                SetStatusMessage((executed ? "Ran " : "Built ") + System.IO.Path.GetFileName(res.OutputErabPath) +
                    string.Format(CultureInfo.InvariantCulture, " in {0} ms", res.ElapsedMs));
            }
            else
            {
                _consoleBox.Text = res.ErrorText;
                SelectDockTab(res.Diagnostics.Count > 0 ? 1 : 0);
                SetStatusBadge(StatusBadgeKind.Error, executed ? "Run failed" : "Build failed");
                SetStatusMessage("Exit code " + res.ExitCode.ToString(CultureInfo.InvariantCulture));
            }
        }

        private string ResolveOutputErabPath()
        {
            if (!_isReadOnlyFile && !string.IsNullOrEmpty(_currentFilePath))
            {
                return System.IO.Path.ChangeExtension(_currentFilePath, ".erab");
            }
            return System.IO.Path.Combine(_workspaceRoot, System.IO.Path.Combine("build", "ude_scratch.erab"));
        }

        // =====================================================================
        // Editor rendering
        // =====================================================================

        private void SetEditorText(string content)
        {
            _suppressTextEvents = true;
            _editor.Text = content ?? string.Empty;
            _lineNumbers.Text = EditorHelper.BuildLineNumbersText(_editor.Text);
            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();
            _suppressTextEvents = false;
        }

        private void RefreshSyntaxHighlighting()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            SyntaxPalette syn = ThemeManager.GetSyntaxPalette(_syntaxTheme);
            SyntaxHighlighter.ApplyHighlighting(_highlightBlock, _editor.Text ?? string.Empty, syn, ui);
        }

        private void UpdateActiveLineBand()
        {
            double bandWidth = _editorStageGrid.ActualWidth > 0 ? _editorStageGrid.ActualWidth : 1200.0;
            double lineHeight = _editorFontSize * _editor.FontFamily.LineSpacing;
            if (lineHeight < _editorFontSize + 2.0)
            {
                lineHeight = _editorFontSize + 4.0;
            }

            double top = 10.0;
            bool resolvedFromCaret = false;
            try
            {
                int safeIndex = Math.Max(0, Math.Min(_editor.CaretIndex, (_editor.Text ?? string.Empty).Length));
                Rect caretRect = _editor.GetRectFromCharacterIndex(safeIndex);
                if (!caretRect.IsEmpty && !double.IsInfinity(caretRect.Top) && !double.IsNaN(caretRect.Top) && caretRect.Height > 0.0)
                {
                    top = caretRect.Top;
                    lineHeight = caretRect.Height;
                    resolvedFromCaret = true;
                }
            }
            catch (Exception)
            {
                resolvedFromCaret = false;
            }

            if (!resolvedFromCaret)
            {
                double scrollY = _editorScroll != null ? _editorScroll.VerticalOffset : 0.0;
                int safeLine = _lastCursorLine > 0 ? _lastCursorLine : 1;
                top = 10.0 + ((safeLine - 1) * lineHeight) - scrollY;
            }

            _activeLineBand.Width = bandWidth;
            _activeLineBand.Height = Math.Max(_editorFontSize + 2.0, lineHeight);
            Canvas.SetLeft(_activeLineBand, 0.0);
            Canvas.SetTop(_activeLineBand, top);
        }

        private void UpdateFileHeader()
        {
            RebuildOpenTabsUi();
            RebuildBreadcrumbUi();
            string name = _activeTab != null ? _activeTab.Title : string.Empty;
            Title = string.IsNullOrEmpty(name)
                ? "ERA UDE"
                : name + (_isDirty ? " \u25CF" : string.Empty) + "  \u2014  " + GetWorkspaceDisplayName() + "  \u2014  ERA UDE";
        }

        private void UpdateProjectWidget()
        {
            string name = GetWorkspaceDisplayName();
            _projectNameText.Text = name;
            _projectBadgeText.Text = BuildProjectInitials(name);
            _projectWidgetBtn.ToolTip = (string.IsNullOrEmpty(_workspaceRoot) ? name : _workspaceRoot)
                + Environment.NewLine + "Click to open another folder (Ctrl+Shift+O)";
        }

        private static string BuildProjectInitials(string name)
        {
            var letters = new StringBuilder(2);
            bool atWordStart = true;
            for (int i = 0; i < (name ?? string.Empty).Length && letters.Length < 2; i++)
            {
                char c = name[i];
                if (!char.IsLetterOrDigit(c))
                {
                    atWordStart = true;
                    continue;
                }
                if (atWordStart || char.IsUpper(c))
                {
                    letters.Append(char.ToUpperInvariant(c));
                }
                atWordStart = false;
            }
            if (letters.Length == 1 && name.Length > 1)
            {
                for (int i = 1; i < name.Length; i++)
                {
                    if (char.IsLetterOrDigit(name[i]))
                    {
                        letters.Append(char.ToUpperInvariant(name[i]));
                        break;
                    }
                }
            }
            return letters.Length == 0 ? "E" : letters.ToString();
        }

        private string GetWorkspaceDisplayName()
        {
            string trimmed = string.IsNullOrEmpty(_workspaceRoot)
                ? string.Empty
                : _workspaceRoot.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
            string name = string.IsNullOrEmpty(trimmed) ? "workspace" : System.IO.Path.GetFileName(trimmed);
            return string.IsNullOrEmpty(name) ? trimmed : name;
        }

        // =====================================================================
        // Status bar
        // =====================================================================

        private void SetStatusMessage(string message)
        {
            _statusText.Text = message ?? string.Empty;
        }

        private void SetStatusBadge(StatusBadgeKind kind, string label)
        {
            _badgeKind = kind;
            _badgeLabel = label ?? string.Empty;
            _badgeText.Text = _badgeLabel;
            ApplyBadgeTheme(ThemeManager.GetUiPalette(_colorMode));
        }

        private void ApplyBadgeTheme(UiPalette ui)
        {
            _badgeText.Text = _badgeLabel;
            Brush tone;
            switch (_badgeKind)
            {
                case StatusBadgeKind.ReaderMode:
                    tone = ui.Orange;
                    break;
                case StatusBadgeKind.Error:
                    tone = ui.Error;
                    break;
                case StatusBadgeKind.Pass:
                case StatusBadgeKind.Ready:
                default:
                    tone = ui.Pass;
                    break;
            }
            _badgeDot.Fill = tone;
            _badgeText.Foreground = tone;
        }

        private void UpdateDockTabStyles()
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            for (int i = 0; i < _bottomTabs.Items.Count; i++)
            {
                var tab = _bottomTabs.Items[i] as TabItem;
                if (tab == null)
                {
                    continue;
                }
                bool isSelected = (i == _bottomTabs.SelectedIndex);
                tab.Background = Brushes.Transparent;
                tab.Foreground = isSelected ? ui.Text : ui.Muted;
                tab.BorderBrush = isSelected ? ui.Accent : Brushes.Transparent;
            }
        }

        private void UpdateStatusBarRight()
        {
            _cursorText.Text = EditorHelper.FormatStatusRight(
                _lastCursorLine,
                _lastCursorCol,
                _syntaxTheme,
                _colorMode);
        }

        // =====================================================================
        // Find
        // =====================================================================

        private bool FindCore(string query, bool forward)
        {
            if (string.IsNullOrEmpty(query))
            {
                _findMatchLabel.Text = string.Empty;
                return false;
            }

            if (!string.Equals(_findInput.Text, query, StringComparison.Ordinal))
            {
                _suppressFindEvents = true;
                _findInput.Text = query;
                _suppressFindEvents = false;
            }

            string text = _editor.Text ?? string.Empty;
            if (text.Length == 0)
            {
                _findMatchLabel.Text = "No results";
                return false;
            }

            int matchIdx = -1;
            if (forward)
            {
                int start = _editor.CaretIndex;
                if (string.Equals(_editor.SelectedText, query, StringComparison.OrdinalIgnoreCase))
                {
                    start = _editor.SelectionStart + _editor.SelectionLength;
                }
                if (start < 0 || start > text.Length)
                {
                    start = 0;
                }

                matchIdx = text.IndexOf(query, start, StringComparison.OrdinalIgnoreCase);
                if (matchIdx < 0 && start > 0)
                {
                    matchIdx = text.IndexOf(query, 0, StringComparison.OrdinalIgnoreCase);
                }
            }
            else
            {
                int start = _editor.SelectionStart - 1;
                if (start < 0)
                {
                    start = text.Length - 1;
                }
                matchIdx = text.LastIndexOf(query, start, StringComparison.OrdinalIgnoreCase);
                if (matchIdx < 0)
                {
                    matchIdx = text.LastIndexOf(query, text.Length - 1, StringComparison.OrdinalIgnoreCase);
                }
            }

            if (matchIdx < 0)
            {
                _findMatchLabel.Text = "No results";
                return false;
            }

            _editor.Focus();
            _editor.CaretIndex = matchIdx;
            _editor.Select(matchIdx, query.Length);

            int line;
            int col;
            EditorHelper.GetLineColumn(text, matchIdx, out line, out col);
            _lastCursorLine = line;
            _lastCursorCol = col;
            _editor.ScrollToLine(Math.Max(0, line - 1));
            UpdateStatusBarRight();
            UpdateActiveLineBand();
            UpdateFindMatchCountLabel(query, matchIdx);
            return true;
        }

        private void UpdateFindMatchCountLabel(string query)
        {
            UpdateFindMatchCountLabel(query, -1);
        }

        private void UpdateFindMatchCountLabel(string query, int currentOffset)
        {
            if (string.IsNullOrEmpty(query))
            {
                _findMatchLabel.Text = string.Empty;
                return;
            }
            string text = _editor.Text ?? string.Empty;
            int total = 0;
            int activeOrdinal = 0;
            int pos = 0;
            while (pos <= text.Length - query.Length)
            {
                int found = text.IndexOf(query, pos, StringComparison.OrdinalIgnoreCase);
                if (found < 0)
                {
                    break;
                }
                total++;
                if (found == currentOffset)
                {
                    activeOrdinal = total;
                }
                pos = found + Math.Max(1, query.Length);
            }

            if (total == 0)
            {
                _findMatchLabel.Text = "No results";
            }
            else if (activeOrdinal > 0)
            {
                _findMatchLabel.Text = string.Format(CultureInfo.InvariantCulture, "{0} of {1}", activeOrdinal, total);
            }
            else
            {
                _findMatchLabel.Text = string.Format(CultureInfo.InvariantCulture, "{0} found", total);
            }
        }

        // =====================================================================
        // Quick search (Ctrl+P)
        // =====================================================================

        private void PopulateQuickSwitcherList(string query)
        {
            UiPalette ui = ThemeManager.GetUiPalette(_colorMode);
            _quickResultsList.Items.Clear();

            List<QuickSwitchEntry> entries = BuildQuickSwitchEntries(query);
            for (int i = 0; i < entries.Count; i++)
            {
                QuickSwitchEntry entry = entries[i];
                var row = new DockPanel { LastChildFill = true };

                var category = new TextBlock
                {
                    Text = entry.Category,
                    Width = 72,
                    FontSize = 11.5,
                    Foreground = entry.Kind == QuickItemKind.EdkFile ? ui.Orange : ui.Muted,
                    VerticalAlignment = VerticalAlignment.Center
                };
                DockPanel.SetDock(category, Dock.Left);
                row.Children.Add(category);

                if (!string.IsNullOrEmpty(entry.Detail))
                {
                    var detail = new TextBlock
                    {
                        Text = entry.Detail,
                        FontSize = 11.5,
                        Foreground = ui.Muted,
                        Margin = new Thickness(12, 0, 0, 0),
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    DockPanel.SetDock(detail, Dock.Right);
                    row.Children.Add(detail);
                }

                row.Children.Add(new TextBlock
                {
                    Text = entry.Title,
                    FontSize = 13,
                    Foreground = ui.Text,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    VerticalAlignment = VerticalAlignment.Center
                });

                _quickResultsList.Items.Add(new ListBoxItem
                {
                    Content = row,
                    Tag = entry,
                    Style = _listItemStyle,
                    Padding = new Thickness(10, 6, 10, 6),
                    Cursor = Cursors.Hand
                });
            }

            if (_quickResultsList.Items.Count > 0)
            {
                _quickResultsList.SelectedIndex = 0;
            }
            else
            {
                _quickResultsList.Items.Add(CreateEmptyStateItem("Nothing matches \u201C" + (query ?? string.Empty).Trim() + "\u201D.", ui));
            }
        }

        private List<QuickSwitchEntry> BuildQuickSwitchEntries(string query)
        {
            string q = (query ?? string.Empty).Trim();
            var all = new List<QuickSwitchEntry>();

            // 1. Workspace files
            if (!string.IsNullOrEmpty(_workspaceRoot) && Directory.Exists(_workspaceRoot))
            {
                try
                {
                    WorkspaceEntry ws = EraWorkspaceService.ScanWorkspace(_workspaceRoot);
                    CollectWorkspaceQuickEntries(ws, all, 80);
                }
                catch (Exception)
                {
                    // Ignore transient scan failures during quick search
                }
            }

            // 2. EDK files
            for (int i = 0; i < _discoveredEdkModules.Count; i++)
            {
                EdkModuleRowInfo mod = _discoveredEdkModules[i];
                if (mod.Entry == null)
                {
                    continue;
                }
                for (int f = 0; f < mod.Entry.Children.Count; f++)
                {
                    WorkspaceEntry fileEntry = mod.Entry.Children[f];
                    if (fileEntry.IsDirectory)
                    {
                        continue;
                    }
                    all.Add(new QuickSwitchEntry
                    {
                        Kind = QuickItemKind.EdkFile,
                        Category = "EDK",
                        Title = mod.ModuleName + " / " + fileEntry.Name,
                        Detail = "read-only",
                        TargetPath = fileEntry.FullPath,
                        IsReadOnly = true,
                        DisplayLabel = "[EDK] " + mod.ModuleName + " — " + fileEntry.Name
                    });
                }
            }

            // 3. Starter templates
            IList<StarterTemplate> templates = EnterpriseTemplates.GetAll();
            for (int i = 0; i < templates.Count; i++)
            {
                StarterTemplate tmpl = templates[i];
                all.Add(new QuickSwitchEntry
                {
                    Kind = QuickItemKind.Template,
                    Category = "Template",
                    Title = tmpl.DisplayName,
                    Detail = tmpl.SuggestedFileName,
                    TemplateId = tmpl.Id,
                    DisplayLabel = "[Template] " + tmpl.DisplayName + " (" + tmpl.SuggestedFileName + ")"
                });
            }

            // 4. Commands
            AddQuickCommand(all, "Run", "F5", "run");
            AddQuickCommand(all, "Build .erab", "Ctrl+B", "build");
            AddQuickCommand(all, "Check for problems", "F7", "check");
            AddQuickCommand(all, "New file", "Ctrl+N", "new_file");
            AddQuickCommand(all, "Open folder", "Ctrl+Shift+O", "open_folder");
            AddQuickCommand(all, "Find in file", "Ctrl+F", "find");
            AddQuickCommand(all, "Show / hide sidebar", "Ctrl+\\", "toggle_sidebar");
            AddQuickCommand(all, "Show / hide output panel", "Ctrl+`", "toggle_dock");
            AddQuickCommand(all, "Toggle word wrap", "View", "toggle_wrap");
            AddQuickCommand(all, "Switch dark / light theme", "View", "toggle_mode");
            AddQuickCommand(all, "Keyboard shortcuts", "F1", "shortcuts");

            if (q.Length == 0)
            {
                return all;
            }

            var filtered = new List<QuickSwitchEntry>();
            for (int i = 0; i < all.Count; i++)
            {
                QuickSwitchEntry entry = all[i];
                if (entry.DisplayLabel.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    entry.Title.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    entry.Category.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0 ||
                    (!string.IsNullOrEmpty(entry.TemplateId) && entry.TemplateId.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                {
                    filtered.Add(entry);
                }
            }
            return filtered;
        }

        private static void CollectWorkspaceQuickEntries(WorkspaceEntry node, List<QuickSwitchEntry> target, int maxFiles)
        {
            if (node == null || target.Count >= maxFiles)
            {
                return;
            }
            if (!node.IsDirectory && File.Exists(node.FullPath))
            {
                string rel = string.IsNullOrEmpty(node.RelativePath) ? node.Name : node.RelativePath;
                target.Add(new QuickSwitchEntry
                {
                    Kind = QuickItemKind.WorkspaceFile,
                    Category = "File",
                    Title = rel,
                    Detail = node.IsReadOnly ? "read-only" : string.Empty,
                    TargetPath = node.FullPath,
                    IsReadOnly = node.IsReadOnly,
                    DisplayLabel = "[File] " + rel
                });
                return;
            }
            for (int i = 0; i < node.Children.Count && target.Count < maxFiles; i++)
            {
                CollectWorkspaceQuickEntries(node.Children[i], target, maxFiles);
            }
        }

        private static void AddQuickCommand(List<QuickSwitchEntry> list, string title, string detail, string commandId)
        {
            list.Add(new QuickSwitchEntry
            {
                Kind = QuickItemKind.Command,
                Category = "Command",
                Title = title,
                Detail = detail,
                CommandId = commandId,
                DisplayLabel = "[Command] " + title + " (" + detail + ")"
            });
        }

        private void ExecuteSelectedQuickItem()
        {
            var item = _quickResultsList.SelectedItem as ListBoxItem;
            if (item == null)
            {
                return;
            }
            var entry = item.Tag as QuickSwitchEntry;
            if (entry == null)
            {
                return;
            }
            CloseQuickSwitcher();

            switch (entry.Kind)
            {
                case QuickItemKind.WorkspaceFile:
                    if (string.Equals(System.IO.Path.GetExtension(entry.TargetPath), ".erab", StringComparison.OrdinalIgnoreCase))
                    {
                        InspectErabFile(entry.TargetPath);
                    }
                    else
                    {
                        LoadFile(entry.TargetPath, entry.IsReadOnly);
                    }
                    break;
                case QuickItemKind.EdkFile:
                    LoadFile(entry.TargetPath, true);
                    break;
                case QuickItemKind.Template:
                    LoadTemplateById(entry.TemplateId);
                    break;
                case QuickItemKind.Command:
                    ExecuteQuickCommand(entry.CommandId);
                    break;
            }
        }

        private void ExecuteQuickCommand(string commandId)
        {
            switch (commandId)
            {
                case "run":
                    RunCurrentProgram();
                    break;
                case "build":
                    BuildCurrentErab();
                    break;
                case "check":
                    RunAnalyzeFromUser();
                    break;
                case "new_file":
                    CreateNewUntitledFile();
                    break;
                case "open_folder":
                    OpenWorkspaceFolderPrompt();
                    break;
                case "find":
                    OpenFindBar();
                    break;
                case "toggle_sidebar":
                    ToggleSidebar();
                    break;
                case "toggle_dock":
                    ToggleDock();
                    break;
                case "toggle_wrap":
                    ToggleWordWrap();
                    break;
                case "toggle_mode":
                    SetColorMode(_colorMode == UiColorMode.Dark ? UiColorMode.Light : UiColorMode.Dark);
                    break;
                case "shortcuts":
                    OpenShortcutsOverlay();
                    break;
            }
        }

        // =====================================================================
        // Smart editing (Enter / Tab / braces / backspace)
        // =====================================================================

        public void HandleEnterInEditor()
        {
            if (_editor.IsReadOnly)
            {
                return;
            }
            EditorEditResult res = EditorHelper.ComputeEnterEdit(
                _editor.Text,
                _editor.SelectionStart,
                _editor.SelectionLength);
            if (res.Handled)
            {
                ApplyEditorEditResult(res);
            }
        }

        public void HandleTabInEditor(bool unindent)
        {
            if (_editor.IsReadOnly)
            {
                return;
            }
            EditorEditResult res = EditorHelper.ComputeTabEdit(
                _editor.Text,
                _editor.SelectionStart,
                _editor.SelectionLength,
                unindent);
            if (res.Handled)
            {
                ApplyEditorEditResult(res);
            }
        }

        public bool HandleTypedBraceInEditor(char ch)
        {
            if (_editor.IsReadOnly)
            {
                return false;
            }
            EditorEditResult res = EditorHelper.ComputeBraceInputEdit(
                _editor.Text,
                _editor.SelectionStart,
                _editor.SelectionLength,
                ch);
            if (res.Handled)
            {
                ApplyEditorEditResult(res);
                return true;
            }
            return false;
        }

        private void OnEditorPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_editor.IsReadOnly)
            {
                return;
            }

            ModifierKeys mods = Keyboard.Modifiers;
            if (e.Key == Key.Return && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == ModifierKeys.None)
            {
                e.Handled = true;
                HandleEnterInEditor();
                return;
            }
            if (e.Key == Key.Tab && (mods & (ModifierKeys.Control | ModifierKeys.Alt)) == ModifierKeys.None)
            {
                e.Handled = true;
                bool unindent = (mods & ModifierKeys.Shift) == ModifierKeys.Shift;
                HandleTabInEditor(unindent);
                return;
            }
            if (e.Key == Key.Back && mods == ModifierKeys.None)
            {
                EditorEditResult pairDel = EditorHelper.ComputePairBackspaceEdit(
                    _editor.Text,
                    _editor.SelectionStart,
                    _editor.SelectionLength);
                if (pairDel.Handled)
                {
                    e.Handled = true;
                    ApplyEditorEditResult(pairDel);
                }
            }
        }

        private void OnEditorPreviewTextInput(object sender, TextCompositionEventArgs e)
        {
            if (_editor.IsReadOnly || string.IsNullOrEmpty(e.Text) || e.Text.Length != 1)
            {
                return;
            }
            char ch = e.Text[0];
            if (ch == '{' || ch == '}')
            {
                if (HandleTypedBraceInEditor(ch))
                {
                    e.Handled = true;
                }
            }
        }

        private void ApplyEditorEditResult(EditorEditResult res)
        {
            _suppressTextEvents = true;
            _editor.Text = res.Text;
            int safeCaret = Math.Max(0, Math.Min(res.CaretIndex, _editor.Text.Length));
            _editor.SelectionLength = 0;
            _editor.CaretIndex = safeCaret;
            _suppressTextEvents = false;

            _isDirty = true;
            if (_activeTab != null)
            {
                _activeTab.IsDirty = true;
                _activeTab.Content = _editor.Text ?? string.Empty;
                _activeTab.CaretIndex = safeCaret;
            }
            EditorHelper.GetLineColumn(_editor.Text, safeCaret, out _lastCursorLine, out _lastCursorCol);
            UpdateStatusBarRight();
            UpdateFileHeader();
            _lineNumbers.Text = EditorHelper.BuildLineNumbersText(_editor.Text);
            RefreshSyntaxHighlighting();
            UpdateActiveLineBand();
            _analyzeTimer.Stop();
            _analyzeTimer.Start();
        }

        // =====================================================================
        // Small building blocks
        // =====================================================================

        private static TextBlock CreateGlyph(string glyph, double size)
        {
            var tb = new TextBlock
            {
                Text = glyph,
                FontFamily = new FontFamily(IconFont),
                FontSize = size,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            TextOptions.SetTextFormattingMode(tb, TextFormattingMode.Ideal);
            return tb;
        }

        private static StackPanel CreateGlyphLabel(string glyph, string label, double glyphSize)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            TextBlock icon = CreateGlyph(glyph, glyphSize);
            icon.Margin = new Thickness(0, 1, 7, 0);
            row.Children.Add(icon);
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
            return row;
        }

        private void ConfigureGhostButton(Button btn, string glyph, string label, string tooltip, RoutedEventHandler onClick)
        {
            btn.Content = CreateGlyphLabel(glyph, label, 12);
            btn.Height = 28;
            btn.Padding = new Thickness(10, 0, 12, 0);
            btn.Margin = new Thickness(2, 0, 2, 0);
            btn.BorderThickness = new Thickness(0);
            btn.Cursor = Cursors.Hand;
            btn.Focusable = false;
            btn.ToolTip = tooltip;
            btn.Click += onClick;
            _ghostButtons.Add(btn);
        }

        private void ConfigureIconButton(Button btn, string glyph, string tooltip, RoutedEventHandler onClick)
        {
            btn.Content = CreateGlyph(glyph, 12);
            btn.Width = 28;
            btn.Height = 28;
            btn.Padding = new Thickness(0);
            btn.Margin = new Thickness(1, 0, 1, 0);
            btn.BorderThickness = new Thickness(0);
            btn.Cursor = Cursors.Hand;
            btn.Focusable = false;
            btn.ToolTip = tooltip;
            btn.Click += onClick;
            _iconButtons.Add(btn);
        }

        private static void ConfigureRailButton(Button btn, string glyph, string label, string tooltip, RoutedEventHandler onClick)
        {
            var stack = new StackPanel { Orientation = Orientation.Vertical, HorizontalAlignment = HorizontalAlignment.Center };
            TextBlock icon = CreateGlyph(glyph, 17);
            icon.Margin = new Thickness(0, 0, 0, 3);
            stack.Children.Add(icon);
            stack.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 10,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            btn.Content = stack;
            btn.Margin = new Thickness(5, 2, 5, 2);
            btn.ToolTip = tooltip;
            btn.Click += onClick;
        }

        private void BuildInputBox(Border host, TextBlock glyph, TextBox input, TextBlock placeholder, string placeholderText, double width, double fontSize)
        {
            host.CornerRadius = new CornerRadius(6);
            host.BorderThickness = new Thickness(1);
            host.Padding = new Thickness(9, 0, 9, 0);
            host.Height = 28;
            if (!double.IsNaN(width))
            {
                host.Width = width;
            }

            var dock = new DockPanel { LastChildFill = true };
            glyph.Text = GlyphSearch;
            glyph.FontFamily = new FontFamily(IconFont);
            glyph.FontSize = 12;
            glyph.VerticalAlignment = VerticalAlignment.Center;
            glyph.Margin = new Thickness(0, 0, 8, 0);
            DockPanel.SetDock(glyph, Dock.Left);
            dock.Children.Add(glyph);

            var layer = new Grid();
            placeholder.Text = placeholderText;
            placeholder.FontSize = fontSize;
            placeholder.IsHitTestVisible = false;
            placeholder.VerticalAlignment = VerticalAlignment.Center;
            placeholder.Margin = new Thickness(2, 0, 0, 0);
            layer.Children.Add(placeholder);

            input.Style = _overlayEditorStyle;
            input.BorderThickness = new Thickness(0);
            input.FontSize = fontSize;
            input.VerticalAlignment = VerticalAlignment.Center;
            input.VerticalContentAlignment = VerticalAlignment.Center;
            layer.Children.Add(input);

            dock.Children.Add(layer);
            host.Child = dock;
        }

        private static void UpdatePlaceholder(TextBox input, TextBlock placeholder)
        {
            placeholder.Visibility = string.IsNullOrEmpty(input.Text) ? Visibility.Visible : Visibility.Collapsed;
        }

        private void ConfigureDockTab(TabItem tab, string header, object content)
        {
            tab.Header = header;
            tab.Content = content;
            tab.Style = _dockTabItemStyle;
            tab.FontSize = 12.5;
            tab.Cursor = Cursors.Hand;
        }

        private void ConfigureReadOnlyTextBox(TextBox box)
        {
            box.Style = _overlayEditorStyle;
            box.IsReadOnly = true;
            box.BorderThickness = new Thickness(0);
            box.FontFamily = new FontFamily(CodeFont);
            box.FontSize = 12.5;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.Padding = new Thickness(16, 10, 16, 10);
            TextOptions.SetTextFormattingMode(box, TextFormattingMode.Display);
        }

        private static System.Windows.Media.Effects.DropShadowEffect CreateSoftShadow()
        {
            return new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 24,
                ShadowDepth = 6,
                Direction = 270,
                Opacity = 0.35,
                Color = Colors.Black
            };
        }

        private static void ApplyControlSelectionColors(FrameworkElement control, UiPalette ui)
        {
            control.Resources[SystemColors.HighlightBrushKey] = ui.AccentSoft;
            control.Resources[SystemColors.HighlightTextBrushKey] = ui.Accent;
            control.Resources[SystemColors.WindowBrushKey] = ui.Panel;
            control.Resources[SystemColors.WindowTextBrushKey] = ui.Text;
            control.Resources[SystemColors.ControlBrushKey] = ui.Chrome;
            control.Resources[SystemColors.ControlTextBrushKey] = ui.Text;
        }

        private static Style CreateFlatTabItemStyle()
        {
            var style = new Style(typeof(TabItem));
            var template = new ControlTemplate(typeof(TabItem));

            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 2));
            borderFactory.SetValue(Border.PaddingProperty, new Thickness(4, 9, 4, 7));
            borderFactory.SetValue(Border.MarginProperty, new Thickness(10, 0, 6, 0));

            var contentFactory = new FrameworkElementFactory(typeof(ContentPresenter));
            contentFactory.SetValue(ContentPresenter.ContentSourceProperty, "Header");
            contentFactory.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            contentFactory.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);

            borderFactory.AppendChild(contentFactory);
            template.VisualTree = borderFactory;

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static Style CreateOverlayEditorStyle()
        {
            var style = new Style(typeof(TextBox));
            var template = new ControlTemplate(typeof(TextBox));

            var borderFactory = new FrameworkElementFactory(typeof(Border));
            borderFactory.SetValue(Border.BackgroundProperty, new TemplateBindingExtension(Control.BackgroundProperty));
            borderFactory.SetValue(Border.BorderBrushProperty, new TemplateBindingExtension(Control.BorderBrushProperty));
            borderFactory.SetValue(Border.BorderThicknessProperty, new TemplateBindingExtension(Control.BorderThicknessProperty));
            borderFactory.SetValue(UIElement.SnapsToDevicePixelsProperty, true);

            var scrollFactory = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
            scrollFactory.SetValue(FrameworkElement.MarginProperty, new Thickness(0));
            scrollFactory.SetValue(Control.PaddingProperty, new Thickness(0));
            scrollFactory.SetValue(Control.FocusableProperty, false);
            scrollFactory.SetValue(Control.BackgroundProperty, Brushes.Transparent);

            borderFactory.AppendChild(scrollFactory);
            template.VisualTree = borderFactory;

            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static Style CreateDockTabControlStyle(UiPalette ui)
        {
            var style = new Style(typeof(TabControl));
            var template = new ControlTemplate(typeof(TabControl));

            var dockFactory = new FrameworkElementFactory(typeof(DockPanel));
            dockFactory.SetValue(DockPanel.LastChildFillProperty, true);

            var headerBorder = new FrameworkElementFactory(typeof(Border));
            headerBorder.SetValue(DockPanel.DockProperty, Dock.Top);
            headerBorder.SetValue(Border.BackgroundProperty, ui.Chrome);
            headerBorder.SetValue(Border.BorderBrushProperty, ui.Border);
            headerBorder.SetValue(Border.BorderThicknessProperty, new Thickness(0, 0, 0, 1));
            headerBorder.SetValue(Border.PaddingProperty, new Thickness(4, 0, 80, 0));

            var tabPanel = new FrameworkElementFactory(typeof(TabPanel));
            tabPanel.SetValue(Panel.IsItemsHostProperty, true);
            headerBorder.AppendChild(tabPanel);
            dockFactory.AppendChild(headerBorder);

            var contentBorder = new FrameworkElementFactory(typeof(Border));
            contentBorder.SetValue(Border.BackgroundProperty, ui.Editor);
            contentBorder.SetValue(Border.BorderThicknessProperty, new Thickness(0));

            var contentPresenter = new FrameworkElementFactory(typeof(ContentPresenter));
            contentPresenter.SetValue(ContentPresenter.ContentSourceProperty, "SelectedContent");
            contentBorder.AppendChild(contentPresenter);
            dockFactory.AppendChild(contentBorder);

            template.VisualTree = dockFactory;
            style.Setters.Add(new Setter(Control.TemplateProperty, template));
            return style;
        }

        private static T FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            if (parent == null)
            {
                return null;
            }
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                T typed = child as T;
                if (typed != null)
                {
                    return typed;
                }
                T nested = FindVisualChild<T>(child);
                if (nested != null)
                {
                    return nested;
                }
            }
            return null;
        }
    }

    /// <summary>
    /// Matches the Windows title bar to the UDE theme (Windows 10 20H1+ / Windows 11). No-op elsewhere.
    /// </summary>
    internal static class NativeTitleBar
    {
        private const int DwmUseImmersiveDarkMode = 20;
        private const int DwmUseImmersiveDarkModeLegacy = 19;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        public static void SetDarkMode(Window window, bool dark)
        {
            try
            {
                IntPtr hwnd = new WindowInteropHelper(window).Handle;
                if (hwnd == IntPtr.Zero)
                {
                    return;
                }
                int value = dark ? 1 : 0;
                if (DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkMode, ref value, sizeof(int)) != 0)
                {
                    DwmSetWindowAttribute(hwnd, DwmUseImmersiveDarkModeLegacy, ref value, sizeof(int));
                }
            }
            catch (Exception)
            {
                // Older Windows: keep the default title bar.
            }
        }
    }

    public static class UdeDesktopMain
    {
        [STAThread]
        public static int Run(string[] args)
        {
            string workspaceRoot = (args != null && args.Length > 0 && !string.IsNullOrEmpty(args[0]))
                ? args[0]
                : Environment.CurrentDirectory;

            var app = Application.Current;
            var window = new EraIdeWindow(workspaceRoot);
            if (app == null)
            {
                app = new Application();
                app.Run(window);
            }
            else
            {
                window.ShowDialog();
            }
            return 0;
        }
    }
}
