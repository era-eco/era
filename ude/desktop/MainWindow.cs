using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Era.Ude.Core;
using Microsoft.Win32;

namespace Era.Ude.Desktop
{
    public sealed class EraIdeWindow : Window
    {
        private static readonly Brush BgDark = CreateBrush(10, 13, 20);
        private static readonly Brush BgPanel = CreateBrush(17, 23, 34);
        private static readonly Brush BgEditor = CreateBrush(14, 20, 30);
        private static readonly Brush BorderLine = CreateBrush(32, 42, 56);
        private static readonly Brush TextPrimary = CreateBrush(238, 244, 251);
        private static readonly Brush TextMuted = CreateBrush(141, 155, 173);
        private static readonly Brush AccentCyan = CreateBrush(99, 229, 218);
        private static readonly Brush AccentGreen = CreateBrush(128, 224, 170);
        private static readonly Brush AccentError = CreateBrush(255, 122, 122);

        private string _workspaceRoot;
        private string _currentFilePath;
        private bool _isDirty;
        private bool _suppressTextEvents;

        private readonly TreeView _fileTree;
        private readonly ListBox _outlineList;
        private readonly TextBox _editor;
        private readonly TextBlock _lineNumbers;
        private readonly ScrollViewer _lineNumberScroll;
        private ScrollViewer _editorScroll;

        private readonly TabControl _bottomTabs;
        private readonly TextBox _consoleBox;
        private readonly ListBox _diagnosticsList;
        private readonly TextBox _bytecodeBox;

        private readonly TextBlock _filePathLabel;
        private readonly TextBlock _statusText;
        private readonly TextBlock _cursorText;
        private readonly TextBlock _badgeText;
        private readonly DispatcherTimer _analyzeTimer;

        public EraIdeWindow(string workspaceRoot)
        {
            _workspaceRoot = string.IsNullOrEmpty(workspaceRoot) ? Environment.CurrentDirectory : Path.GetFullPath(workspaceRoot);

            Title = "ERA UDE - Local Development Environment";
            Width = 1280;
            Height = 820;
            MinWidth = 900;
            MinHeight = 600;
            Background = BgDark;
            Foreground = TextPrimary;
            FontFamily = new FontFamily("Segoe UI");

            ImageSource windowIcon = ProjectTreeHelper.TryLoadIcon(_workspaceRoot, "era-logo-128.png");
            if (windowIcon != null)
            {
                Icon = windowIcon;
            }

            _fileTree = new TreeView();
            _outlineList = new ListBox();
            _editor = new TextBox();
            _lineNumbers = new TextBlock();
            _lineNumberScroll = new ScrollViewer();
            _bottomTabs = new TabControl();
            _consoleBox = new TextBox();
            _diagnosticsList = new ListBox();
            _bytecodeBox = new TextBox();
            _filePathLabel = new TextBlock();
            _statusText = new TextBlock();
            _cursorText = new TextBlock();
            _badgeText = new TextBlock();

            _analyzeTimer = new DispatcherTimer();
            _analyzeTimer.Interval = TimeSpan.FromMilliseconds(250);
            _analyzeTimer.Tick += OnAnalyzeTimerTick;

            BuildLayout();
            BindEvents();
            RefreshWorkspaceTree();
            LoadSampleSnippet();
        }

        private void BuildLayout()
        {
            var rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top Toolbar
            var topBar = new Border
            {
                Background = BgPanel,
                BorderBrush = BorderLine,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 8, 12, 8)
            };
            var topDock = new DockPanel();

            var brandRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 16, 0)
            };
            ImageSource brandLogo = ProjectTreeHelper.TryLoadIcon(_workspaceRoot, "era-logo-32.png");
            if (brandLogo != null)
            {
                brandRow.Children.Add(new Image
                {
                    Source = brandLogo,
                    Width = 22,
                    Height = 22,
                    Margin = new Thickness(0, 0, 8, 0),
                    VerticalAlignment = VerticalAlignment.Center
                });
            }
            brandRow.Children.Add(new TextBlock
            {
                Text = "ERA UDE",
                Foreground = AccentCyan,
                FontWeight = FontWeights.Bold,
                FontSize = 15,
                VerticalAlignment = VerticalAlignment.Center
            });
            DockPanel.SetDock(brandRow, Dock.Left);
            topDock.Children.Add(brandRow);

            var buttonPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            AddToolbarButton(buttonPanel, "New", delegate { NewFile(); });
            AddToolbarButton(buttonPanel, "Sample", delegate { LoadSampleSnippet(); });
            AddToolbarButton(buttonPanel, "Open File", delegate { OpenFileDialogPrompt(); });
            AddToolbarButton(buttonPanel, "Save (Ctrl+S)", delegate { SaveCurrentFile(); });
            AddToolbarButton(buttonPanel, "Refresh Tree", delegate { RefreshWorkspaceTree(); });
            AddToolbarButton(buttonPanel, "Check (F7)", delegate { RunAnalyze(); });
            AddToolbarButton(buttonPanel, "Build .erab (Ctrl+B)", delegate { BuildCurrentErab(); });
            AddToolbarButton(buttonPanel, "Run (F5)", delegate { RunCurrentProgram(); });
            DockPanel.SetDock(buttonPanel, Dock.Left);
            topDock.Children.Add(buttonPanel);

            _badgeText.Text = "READY";
            _badgeText.Foreground = AccentGreen;
            _badgeText.FontWeight = FontWeights.SemiBold;
            _badgeText.VerticalAlignment = VerticalAlignment.Center;
            _badgeText.HorizontalAlignment = HorizontalAlignment.Right;
            topDock.Children.Add(_badgeText);

            topBar.Child = topDock;
            Grid.SetRow(topBar, 0);
            rootGrid.Children.Add(topBar);

            // Main Split Area
            var mainGrid = new Grid();
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4) });
            mainGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left Sidebar (Explorer + Outline)
            var leftGrid = new Grid { Background = BgPanel };
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            leftGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            var expHeader = MakeSectionHeader("WORKSPACE (.era / .erab)");
            Grid.SetRow(expHeader, 0);
            leftGrid.Children.Add(expHeader);

            _fileTree.Background = BgPanel;
            _fileTree.Foreground = TextPrimary;
            _fileTree.BorderThickness = new Thickness(0);
            Grid.SetRow(_fileTree, 1);
            leftGrid.Children.Add(_fileTree);

            var outHeader = MakeSectionHeader("FUNCTIONS OUTLINE");
            Grid.SetRow(outHeader, 2);
            leftGrid.Children.Add(outHeader);

            _outlineList.Background = BgPanel;
            _outlineList.Foreground = AccentCyan;
            _outlineList.BorderThickness = new Thickness(0);
            _outlineList.FontFamily = new FontFamily("Consolas");
            _outlineList.FontSize = 12;
            Grid.SetRow(_outlineList, 3);
            leftGrid.Children.Add(_outlineList);

            Grid.SetColumn(leftGrid, 0);
            mainGrid.Children.Add(leftGrid);

            var vSplit = new GridSplitter
            {
                Width = 4,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = BorderLine
            };
            Grid.SetColumn(vSplit, 1);
            mainGrid.Children.Add(vSplit);

            // Right Content (Editor top + Inspector tabs bottom)
            var rightGrid = new Grid();
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2, GridUnitType.Star) });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(4) });
            rightGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star), MinHeight = 170 });

            var fileBar = new Border
            {
                Background = BgPanel,
                BorderBrush = BorderLine,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(12, 6, 12, 6)
            };
            _filePathLabel.Text = "<untitled.era>";
            _filePathLabel.Foreground = TextMuted;
            _filePathLabel.FontFamily = new FontFamily("Consolas");
            _filePathLabel.FontSize = 12;
            fileBar.Child = _filePathLabel;
            Grid.SetRow(fileBar, 0);
            rightGrid.Children.Add(fileBar);

            // Editor + Line Gutter
            var editorContainer = new Grid { Background = BgEditor };
            editorContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
            editorContainer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _lineNumbers.FontFamily = new FontFamily("Consolas");
            _lineNumbers.FontSize = 14;
            _lineNumbers.Foreground = TextMuted;
            _lineNumbers.TextAlignment = TextAlignment.Right;
            _lineNumbers.Padding = new Thickness(6, 10, 10, 10);
            _lineNumbers.Text = "1";

            _lineNumberScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _lineNumberScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
            _lineNumberScroll.Content = _lineNumbers;
            _lineNumberScroll.Background = BgPanel;
            Grid.SetColumn(_lineNumberScroll, 0);
            editorContainer.Children.Add(_lineNumberScroll);

            _editor.Background = BgEditor;
            _editor.Foreground = TextPrimary;
            _editor.CaretBrush = AccentCyan;
            _editor.BorderThickness = new Thickness(0);
            _editor.FontFamily = new FontFamily("Consolas");
            _editor.FontSize = 14;
            _editor.AcceptsReturn = true;
            _editor.AcceptsTab = true;
            _editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            _editor.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            _editor.Padding = new Thickness(10);
            Grid.SetColumn(_editor, 1);
            editorContainer.Children.Add(_editor);

            Grid.SetRow(editorContainer, 1);
            rightGrid.Children.Add(editorContainer);

            var hSplit = new GridSplitter
            {
                Height = 4,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                Background = BorderLine
            };
            Grid.SetRow(hSplit, 2);
            rightGrid.Children.Add(hSplit);

            // Bottom Tabs
            _bottomTabs.Background = BgPanel;
            _bottomTabs.BorderBrush = BorderLine;

            ConfigureReadOnlyTextBox(_consoleBox);
            ConfigureReadOnlyTextBox(_bytecodeBox);

            _diagnosticsList.Background = BgEditor;
            _diagnosticsList.Foreground = AccentError;
            _diagnosticsList.BorderThickness = new Thickness(0);
            _diagnosticsList.FontFamily = new FontFamily("Consolas");
            _diagnosticsList.FontSize = 12;

            _bottomTabs.Items.Add(MakeTab("Output Console", _consoleBox));
            _bottomTabs.Items.Add(MakeTab("Diagnostics", _diagnosticsList));
            _bottomTabs.Items.Add(MakeTab(".erab Bytecode", _bytecodeBox));

            Grid.SetRow(_bottomTabs, 3);
            rightGrid.Children.Add(_bottomTabs);

            Grid.SetColumn(rightGrid, 2);
            mainGrid.Children.Add(rightGrid);

            Grid.SetRow(mainGrid, 1);
            rootGrid.Children.Add(mainGrid);

            // Status Bar
            var statusBar = new Border
            {
                Background = BgPanel,
                BorderBrush = BorderLine,
                BorderThickness = new Thickness(0, 1, 0, 0),
                Padding = new Thickness(12, 5, 12, 5)
            };
            var statusDock = new DockPanel();
            _statusText.Text = "Workspace: " + _workspaceRoot;
            _statusText.Foreground = TextMuted;
            _statusText.FontSize = 12;
            DockPanel.SetDock(_statusText, Dock.Left);
            statusDock.Children.Add(_statusText);

            _cursorText.Text = "Ln 1, Col 1";
            _cursorText.Foreground = TextMuted;
            _cursorText.FontSize = 12;
            _cursorText.HorizontalAlignment = HorizontalAlignment.Right;
            statusDock.Children.Add(_cursorText);

            statusBar.Child = statusDock;
            Grid.SetRow(statusBar, 2);
            rootGrid.Children.Add(statusBar);

            Content = rootGrid;
        }

        private void BindEvents()
        {
            _editor.TextChanged += OnEditorTextChanged;
            _editor.SelectionChanged += OnEditorSelectionChanged;
            _editor.Loaded += delegate
            {
                _editorScroll = FindVisualChild<ScrollViewer>(_editor);
                if (_editorScroll != null)
                {
                    _editorScroll.ScrollChanged += delegate(object s, ScrollChangedEventArgs e)
                    {
                        _lineNumberScroll.ScrollToVerticalOffset(e.VerticalOffset);
                    };
                }
            };

            _fileTree.SelectedItemChanged += OnFileTreeSelected;
            _outlineList.SelectionChanged += OnOutlineSelected;
            _diagnosticsList.SelectionChanged += OnDiagnosticSelected;
            KeyDown += OnWindowKeyDown;
        }

        private void OnWindowKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F5)
            {
                e.Handled = true;
                RunCurrentProgram();
            }
            else if (e.Key == Key.F7)
            {
                e.Handled = true;
                RunAnalyze();
            }
            else if (e.Key == Key.S && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                e.Handled = true;
                SaveCurrentFile();
            }
            else if (e.Key == Key.B && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                e.Handled = true;
                BuildCurrentErab();
            }
        }

        private void OnEditorTextChanged(object sender, TextChangedEventArgs e)
        {
            if (_suppressTextEvents)
            {
                return;
            }
            _isDirty = true;
            UpdateFileHeader();
            _lineNumbers.Text = EditorHelper.BuildLineNumbersText(_editor.Text);
            _analyzeTimer.Stop();
            _analyzeTimer.Start();
        }

        private void OnEditorSelectionChanged(object sender, RoutedEventArgs e)
        {
            int line;
            int col;
            EditorHelper.GetLineColumn(_editor.Text, _editor.CaretIndex, out line, out col);
            _cursorText.Text = string.Format(CultureInfo.InvariantCulture, "Ln {0}, Col {1}", line, col);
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

            if (string.Equals(Path.GetExtension(entry.FullPath), ".erab", StringComparison.OrdinalIgnoreCase))
            {
                InspectErabFile(entry.FullPath);
                return;
            }

            LoadFile(entry.FullPath);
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
                JumpToLocation(sym.Line, sym.Column);
            }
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

        private void JumpToLocation(int line, int column)
        {
            int offset = EditorHelper.ComputeCharOffset(_editor.Text, line, column);
            _editor.Focus();
            _editor.CaretIndex = offset;
            _editor.ScrollToLine(Math.Max(0, line - 1));
        }

        private void RefreshWorkspaceTree()
        {
            try
            {
                ProjectTreeHelper.PopulateTree(_fileTree, _workspaceRoot);
            }
            catch (Exception ex)
            {
                _statusText.Text = "Workspace scan failed: " + ex.Message;
            }
        }

        private void NewFile()
        {
            _currentFilePath = null;
            SetEditorText("// New ERA source file\r\nfunction main.\r\n    print 0.\r\n");
            _isDirty = false;
            UpdateFileHeader();
            RunAnalyze();
        }

        private void LoadSampleSnippet()
        {
            _currentFilePath = null;
            SetEditorText(EditorHelper.DefaultSampleCode);
            _isDirty = false;
            UpdateFileHeader();
            RunAnalyze();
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
                if (string.Equals(Path.GetExtension(dlg.FileName), ".erab", StringComparison.OrdinalIgnoreCase))
                {
                    InspectErabFile(dlg.FileName);
                }
                else
                {
                    LoadFile(dlg.FileName);
                }
            }
        }

        private void LoadFile(string path)
        {
            try
            {
                string content = File.ReadAllText(path, Encoding.UTF8);
                _currentFilePath = path;
                SetEditorText(content);
                _isDirty = false;
                UpdateFileHeader();
                RunAnalyze();
            }
            catch (Exception ex)
            {
                _consoleBox.Text = "Failed to open file: " + ex.Message;
                _bottomTabs.SelectedIndex = 0;
            }
        }

        private bool SaveCurrentFile()
        {
            if (string.IsNullOrEmpty(_currentFilePath))
            {
                var dlg = new SaveFileDialog
                {
                    InitialDirectory = Directory.Exists(_workspaceRoot) ? _workspaceRoot : Environment.CurrentDirectory,
                    Filter = "ERA source (*.era)|*.era",
                    FileName = "program.era"
                };
                if (dlg.ShowDialog(this) != true)
                {
                    return false;
                }
                _currentFilePath = dlg.FileName;
            }

            try
            {
                File.WriteAllText(_currentFilePath, _editor.Text ?? string.Empty, new UTF8Encoding(false));
                _isDirty = false;
                UpdateFileHeader();
                RefreshWorkspaceTree();
                _statusText.Text = "Saved " + _currentFilePath;
                return true;
            }
            catch (Exception ex)
            {
                _statusText.Text = "Save error: " + ex.Message;
                return false;
            }
        }

        private void InspectErabFile(string erabPath)
        {
            try
            {
                _bytecodeBox.Text = ErabDisassembler.DisassembleFile(erabPath);
                _bottomTabs.SelectedIndex = 2;
                _statusText.Text = "Inspected .erab: " + erabPath;
            }
            catch (Exception ex)
            {
                _consoleBox.Text = "Failed to inspect .erab: " + ex.Message;
                _bottomTabs.SelectedIndex = 0;
            }
        }

        private AnalyzeResult RunAnalyze()
        {
            string targetPath = string.IsNullOrEmpty(_currentFilePath) ? "<untitled.era>" : _currentFilePath;
            AnalyzeResult res = EraWorkspaceService.Analyze(targetPath, _editor.Text);

            _outlineList.Items.Clear();
            for (int i = 0; i < res.Symbols.Count; i++)
            {
                FunctionSymbolInfo sym = res.Symbols[i];
                var item = new ListBoxItem
                {
                    Content = string.Format(CultureInfo.InvariantCulture, "L{0}: {1}", sym.Line, sym.Signature),
                    Tag = sym
                };
                _outlineList.Items.Add(item);
            }

            _diagnosticsList.Items.Clear();
            for (int i = 0; i < res.Diagnostics.Count; i++)
            {
                UdeDiagnostic diag = res.Diagnostics[i];
                var item = new ListBoxItem
                {
                    Content = diag.ToString(),
                    Tag = diag
                };
                _diagnosticsList.Items.Add(item);
            }

            if (res.Success)
            {
                _bytecodeBox.Text = res.Disassembly;
                _badgeText.Text = string.Format(CultureInfo.InvariantCulture, "OK ({0} tokens)", res.TokenCount);
                _badgeText.Foreground = AccentGreen;
            }
            else
            {
                _badgeText.Text = string.Format(CultureInfo.InvariantCulture, "{0} ERROR", res.Diagnostics.Count);
                _badgeText.Foreground = AccentError;
            }

            return res;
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
            if (res.Success)
            {
                _bytecodeBox.Text = res.Disassembly;
                _diagnosticsList.Items.Clear();
                var sb = new StringBuilder();
                if (executed)
                {
                    sb.Append(res.Stdout);
                    if (!res.Stdout.EndsWith("\n", StringComparison.Ordinal))
                    {
                        sb.AppendLine();
                    }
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
                _bottomTabs.SelectedIndex = 0;
                _badgeText.Text = executed ? "RUN OK" : "BUILD OK";
                _badgeText.Foreground = AccentGreen;
                _statusText.Text = "Compiled to " + res.OutputErabPath;
            }
            else
            {
                _consoleBox.Text = res.ErrorText;
                _bottomTabs.SelectedIndex = res.Diagnostics.Count > 0 ? 1 : 0;
                _badgeText.Text = "FAILED";
                _badgeText.Foreground = AccentError;
                _statusText.Text = "Failed (" + res.ExitCode.ToString(CultureInfo.InvariantCulture) + ")";
            }
        }

        private string ResolveOutputErabPath()
        {
            if (!string.IsNullOrEmpty(_currentFilePath))
            {
                return Path.ChangeExtension(_currentFilePath, ".erab");
            }
            return Path.Combine(_workspaceRoot, Path.Combine("build", "ude_scratch.erab"));
        }

        private void SetEditorText(string content)
        {
            _suppressTextEvents = true;
            _editor.Text = content ?? string.Empty;
            _lineNumbers.Text = EditorHelper.BuildLineNumbersText(_editor.Text);
            _suppressTextEvents = false;
        }

        private void UpdateFileHeader()
        {
            string name = string.IsNullOrEmpty(_currentFilePath) ? "<untitled.era>" : _currentFilePath;
            _filePathLabel.Text = _isDirty ? (name + " *") : name;
        }

        private static void AddToolbarButton(Panel panel, string text, RoutedEventHandler onClick)
        {
            var btn = new Button
            {
                Content = text,
                Margin = new Thickness(0, 0, 6, 0),
                Padding = new Thickness(10, 4, 10, 4),
                Background = BgEditor,
                Foreground = TextPrimary,
                BorderBrush = BorderLine,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };
            btn.Click += onClick;
            panel.Children.Add(btn);
        }

        private static Border MakeSectionHeader(string title)
        {
            return new Border
            {
                Background = BgDark,
                BorderBrush = BorderLine,
                BorderThickness = new Thickness(0, 1, 0, 1),
                Padding = new Thickness(10, 5, 10, 5),
                Child = new TextBlock
                {
                    Text = title,
                    Foreground = TextMuted,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold
                }
            };
        }

        private static TabItem MakeTab(string header, object content)
        {
            return new TabItem
            {
                Header = header,
                Content = content,
                Foreground = TextPrimary,
                Background = BgPanel
            };
        }

        private static void ConfigureReadOnlyTextBox(TextBox box)
        {
            box.IsReadOnly = true;
            box.Background = BgEditor;
            box.Foreground = TextPrimary;
            box.BorderThickness = new Thickness(0);
            box.FontFamily = new FontFamily("Consolas");
            box.FontSize = 13;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.HorizontalScrollBarVisibility = ScrollBarVisibility.Auto;
            box.Padding = new Thickness(10);
        }

        private static Brush CreateBrush(byte r, byte g, byte b)
        {
            var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
            brush.Freeze();
            return brush;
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
