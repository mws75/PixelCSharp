using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using Microsoft.Win32;

namespace PixelFaviconStudio
{
    public partial class MainWindow : Window
    {
        /* ================================================================
         *  TYPES
         * ================================================================ */

        enum Tool { Pen, Eraser, Fill, Eyedropper }

        class Design
        {
            public string Name;
            public int Size;
            public Color[,] Pixels = new Color[64, 64];
            public Tool Tool = Tool.Pen;
            public int BrushSize = 1; // 1..5
            public Color CurrentColor = Colors.Black;
            public List<Color[,]> History = new();
            public int HistIdx;

            public Design(string name, int size = 16)
            {
                Name = name;
                Size = size;
                PushHistory();
            }

            public void PushHistory()
            {
                if (HistIdx < History.Count - 1)
                    History.RemoveRange(HistIdx + 1, History.Count - HistIdx - 1);
                var snap = new Color[64, 64];
                Array.Copy(Pixels, snap, Pixels.Length);
                History.Add(snap);
                if (History.Count > 64) History.RemoveAt(0);
                HistIdx = History.Count - 1;
            }

            public bool CanUndo => HistIdx > 0;
            public bool CanRedo => HistIdx < History.Count - 1;
            public void Undo() { if (CanUndo) { HistIdx--; Array.Copy(History[HistIdx], Pixels, Pixels.Length); } }
            public void Redo() { if (CanRedo) { HistIdx++; Array.Copy(History[HistIdx], Pixels, Pixels.Length); } }
        }

        /* Custom slider — simple colored bar with drag interaction */
        class ColorSlider : Grid
        {
            readonly Border fill;
            byte val;
            bool drag;
            public byte Value { get => val; set { val = value; Refresh(); } }
            public event Action<byte>? Changed;

            public ColorSlider(Color barColor, byte init)
            {
                Height = 14; Margin = new Thickness(0, 3, 0, 3); Cursor = Cursors.Hand;
                var bg = Freeze(new SolidColorBrush(Color.FromRgb(55, 60, 78)));
                var fg = Freeze(new SolidColorBrush(barColor));
                Children.Add(new Border { Background = bg, CornerRadius = new CornerRadius(7) });
                fill = new Border { Background = fg, CornerRadius = new CornerRadius(7), HorizontalAlignment = HorizontalAlignment.Left, Width = 0 };
                Children.Add(fill);
                val = init;
                SizeChanged += (_, _) => Refresh();
                MouseLeftButtonDown += (_, e) => { drag = true; CaptureMouse(); Upd(e); };
                MouseMove += (_, e) => { if (drag) Upd(e); };
                MouseLeftButtonUp += (_, _) => { drag = false; ReleaseMouseCapture(); };
            }

            void Upd(MouseEventArgs e)
            {
                double r = Math.Clamp(e.GetPosition(this).X / Math.Max(1, ActualWidth), 0, 1);
                val = (byte)(r * 255);
                Refresh();
                Changed?.Invoke(val);
            }

            void Refresh() { if (ActualWidth > 0) fill.Width = ActualWidth * (val / 255.0); }
        }

        /* ================================================================
         *  PALETTE & THEME BRUSHES
         * ================================================================ */

        static SolidColorBrush Freeze(SolidColorBrush b) { b.Freeze(); return b; }
        static SolidColorBrush Br(byte r, byte g, byte b) => Freeze(new SolidColorBrush(Color.FromRgb(r, g, b)));

        static readonly Color[] PaletteColors = {
            C(0,0,0), C(255,255,255), C(255,0,0), C(0,255,0), C(0,0,255),
            C(255,255,0), C(255,0,255), C(0,255,255), C(255,136,0), C(136,0,255),
            C(0,136,255), C(255,0,136), C(136,255,0), C(0,255,136), C(136,136,136),
            C(170,170,170), C(204,204,204), C(68,68,68), C(34,34,34), C(255,68,68),
            C(68,255,68), C(68,68,255), C(255,170,0), C(170,0,255), C(0,170,255),
        };
        static Color C(byte r, byte g, byte b) => Color.FromRgb(r, g, b);

        static readonly SolidColorBrush BgBrush = Br(26, 29, 39);
        static readonly SolidColorBrush FgBrush = Br(228, 232, 237);
        static readonly SolidColorBrush PrimaryBrush = Br(37, 201, 176);
        static readonly SolidColorBrush CardBrush = Br(35, 39, 55);
        static readonly SolidColorBrush MutedBrush = Br(55, 60, 78);
        static readonly SolidColorBrush GridLineBrush = Br(60, 65, 85);
        static readonly SolidColorBrush DangerBrush = Br(217, 58, 58);
        static readonly SolidColorBrush DimBrush = Br(140, 145, 160);
        static readonly SolidColorBrush CheckLBrush = Br(45, 48, 65);
        static readonly SolidColorBrush CheckDBrush = Br(55, 58, 75);
        static readonly SolidColorBrush SecondaryBrush = Br(44, 48, 68);
        static readonly SolidColorBrush TabBgBrush = Br(30, 34, 48);

        readonly Dictionary<uint, SolidColorBrush> _brushCache = new();
        SolidColorBrush GetBrush(Color c)
        {
            uint key = ((uint)c.A << 24) | ((uint)c.R << 16) | ((uint)c.G << 8) | c.B;
            if (!_brushCache.TryGetValue(key, out var b))
            {
                b = Freeze(new SolidColorBrush(c));
                _brushCache[key] = b;
            }
            return b;
        }

        /* ================================================================
         *  STATE
         * ================================================================ */

        const int CellPx = 12;

        readonly List<Design> _designs = new();
        int _activeIdx;
        Design Active => _designs[_activeIdx];

        bool _drawing;
        int _lastPx, _lastPy;

        Rectangle[,]? _cells;
        Rectangle? _hover;
        readonly Border[] _toolBtns = new Border[4];
        Border? _colorSwatch;
        TextBox? _hexInput;
        bool _hexUpdating; // prevent re-entry when we programmatically set hex text
        ColorSlider? _slR, _slG, _slB;
        Border? _btnUndo, _btnRedo;
        Image? _tabPreviewIcon, _actualPreview, _scaledPreview;
        readonly Border[] _sizeBtns = new Border[4];
        readonly Border[] _brushBtns = new Border[5];

        /* ================================================================
         *  CONSTRUCTOR
         * ================================================================ */

        public MainWindow()
        {
            InitializeComponent();
            _designs.Add(new Design("Design 1"));
            _activeIdx = 0;

            BuildLeftPanel();
            BuildRightPanel();
            BuildExportButtons();
            RebuildTabBar();

            Loaded += (_, _) => { SetupCanvas(); UpdateAll(); };
            PreviewKeyDown += OnKeyDown;
        }

        /* ================================================================
         *  UI BUILDERS — Left Panel
         * ================================================================ */

        TextBlock Header(string text) => new()
        {
            Text = text, FontSize = 11, Foreground = DimBrush,
            FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 6)
        };

        Border Separator() => new()
        {
            Height = 1, Background = MutedBrush, Margin = new Thickness(0, 8, 0, 4)
        };

        Border MakeButton(string text, Action onClick, SolidColorBrush? bg = null)
        {
            var tb = new TextBlock
            {
                Text = text, Foreground = FgBrush, FontSize = 13,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            var bd = new Border
            {
                Background = bg ?? CardBrush,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 6, 12, 6),
                Margin = new Thickness(0, 2, 0, 2),
                Cursor = Cursors.Hand,
                Child = tb
            };
            bd.MouseEnter += (_, _) =>
            {
                if (bd.Background != PrimaryBrush) bd.Background = MutedBrush;
            };
            bd.MouseLeave += (_, _) => UpdateToolVisuals();
            bd.MouseLeftButtonDown += (_, _) => onClick();
            return bd;
        }

        void BuildLeftPanel()
        {
            var p = LeftPanel;

            // TOOLS
            p.Children.Add(Header("TOOLS"));
            string[] names = { "Pen (P)", "Eraser (E)", "Fill (F)", "Pick (I)" };
            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                var btn = MakeButton(names[i], () => { Active.Tool = (Tool)idx; UpdateToolVisuals(); });
                _toolBtns[i] = btn;
                p.Children.Add(btn);
            }

            // BRUSH SIZE
            p.Children.Add(Header("BRUSH SIZE"));
            var brushRow = new Grid();
            for (int i = 0; i < 5; i++)
                brushRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (int i = 0; i < 5; i++)
            {
                int sz = i + 1;
                string label = sz == 1 ? "1" : $"{sz}x{sz}";
                var btn = MakeButton(label, () => { Active.BrushSize = sz; UpdateBrushButtons(); UpdateHoverSize(); });
                btn.Padding = new Thickness(2, 6, 2, 6);
                if (btn.Child is TextBlock tb2) tb2.FontSize = 11;
                Grid.SetColumn(btn, i);
                brushRow.Children.Add(btn);
                _brushBtns[i] = btn;
            }
            p.Children.Add(brushRow);

            p.Children.Add(Separator());

            // COLOR
            p.Children.Add(Header("COLOR"));
            var colorRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 6) };
            _colorSwatch = new Border
            {
                Width = 40, Height = 40, CornerRadius = new CornerRadius(6),
                BorderBrush = FgBrush, BorderThickness = new Thickness(1.5),
                Background = Brushes.Black
            };
            colorRow.Children.Add(_colorSwatch);
            _hexInput = new TextBox
            {
                Text = "#000000", Foreground = FgBrush, FontSize = 14,
                FontFamily = new FontFamily("Consolas"),
                Background = CardBrush,
                BorderBrush = MutedBrush, BorderThickness = new Thickness(1),
                CaretBrush = FgBrush,
                MaxLength = 7, Width = 90, Height = 28,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(6, 0, 4, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            };
            _hexInput.GotFocus += (_, _) => { if (_hexInput.Text.StartsWith("#")) _hexInput.SelectAll(); };
            _hexInput.KeyDown += (_, e) => { if (e.Key == Key.Enter) ApplyHexInput(); };
            _hexInput.LostFocus += (_, _) => ApplyHexInput();
            colorRow.Children.Add(_hexInput);
            p.Children.Add(colorRow);

            // Palette grid
            var wrap = new WrapPanel { Margin = new Thickness(0, 0, 0, 6) };
            foreach (var c in PaletteColors)
            {
                Color cc = c;
                var swatch = new Border
                {
                    Width = 30, Height = 30, Margin = new Thickness(2),
                    CornerRadius = new CornerRadius(4),
                    Background = GetBrush(cc),
                    BorderBrush = MutedBrush, BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand
                };
                swatch.MouseEnter += (_, _) => swatch.BorderBrush = FgBrush;
                swatch.MouseLeave += (_, _) => swatch.BorderBrush = MutedBrush;
                swatch.MouseLeftButtonDown += (_, _) =>
                {
                    Active.CurrentColor = cc;
                    UpdateColorDisplay();
                };
                wrap.Children.Add(swatch);
            }
            p.Children.Add(wrap);

            // RGB sliders
            var slGrid = new Grid { Margin = new Thickness(0, 4, 0, 0) };
            slGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(18) });
            slGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            slGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            slGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            slGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            void AddSlider(int row, string label, Color barCol, Action<ColorSlider> store)
            {
                var lbl = new TextBlock
                {
                    Text = label, Foreground = GetBrush(barCol), FontSize = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetRow(lbl, row); Grid.SetColumn(lbl, 0);
                slGrid.Children.Add(lbl);

                var sl = new ColorSlider(barCol, 0);
                sl.Changed += (_) => OnSliderChanged();
                Grid.SetRow(sl, row); Grid.SetColumn(sl, 1);
                slGrid.Children.Add(sl);
                store(sl);
            }

            AddSlider(0, "R", Color.FromRgb(255, 100, 100), s => _slR = s);
            AddSlider(1, "G", Color.FromRgb(100, 255, 100), s => _slG = s);
            AddSlider(2, "B", Color.FromRgb(100, 100, 255), s => _slB = s);
            p.Children.Add(slGrid);

            p.Children.Add(Separator());

            // ACTIONS
            p.Children.Add(Header("ACTIONS"));
            var actRow = new Grid();
            actRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(4, GridUnitType.Pixel) });
            actRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _btnUndo = MakeButton("Undo ^Z", DoUndo);
            Grid.SetColumn(_btnUndo, 0);
            actRow.Children.Add(_btnUndo);

            _btnRedo = MakeButton("Redo ^Y", DoRedo);
            Grid.SetColumn(_btnRedo, 2);
            actRow.Children.Add(_btnRedo);
            p.Children.Add(actRow);

            var clearBtn = MakeButton("Clear", DoClear);
            p.Children.Add(clearBtn);
        }

        /* ================================================================
         *  UI BUILDERS — Right Panel
         * ================================================================ */

        void BuildRightPanel()
        {
            var p = RightPanel;

            // CANVAS SIZE
            p.Children.Add(Header("CANVAS SIZE"));
            int[] sizes = { 16, 32, 48, 64 };
            for (int i = 0; i < 4; i++)
            {
                int sz = sizes[i];
                int idx = i;
                var btn = MakeButton($"{sz} x {sz}", () => ChangeSize(sz));
                _sizeBtns[idx] = btn;
                p.Children.Add(btn);
            }

            p.Children.Add(Separator());

            // PREVIEW
            p.Children.Add(Header("PREVIEW"));

            // Browser tab mock
            p.Children.Add(new TextBlock { Text = "Browser tab:", FontSize = 11, Foreground = DimBrush, Margin = new Thickness(0, 0, 0, 4) });
            var tabMock = new Border
            {
                Background = Br(50, 54, 72),
                CornerRadius = new CornerRadius(8, 8, 0, 0),
                Padding = new Thickness(0),
                Margin = new Thickness(0, 0, 0, 10),
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            // The "tab" row inside the mock browser bar
            var tabRow = new Border
            {
                Background = Br(38, 42, 58),
                CornerRadius = new CornerRadius(6, 6, 0, 0),
                Margin = new Thickness(6, 6, 6, 0),
                Padding = new Thickness(8, 5, 12, 5)
            };
            var tabContent = new StackPanel { Orientation = Orientation.Horizontal };
            _tabPreviewIcon = new Image { Width = 16, Height = 16, Margin = new Thickness(0, 0, 6, 0) };
            RenderOptions.SetBitmapScalingMode(_tabPreviewIcon, BitmapScalingMode.NearestNeighbor);
            tabContent.Children.Add(_tabPreviewIcon);
            tabContent.Children.Add(new TextBlock
            {
                Text = "My Site", Foreground = DimBrush, FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center
            });
            tabRow.Child = tabContent;
            // Address bar below tab
            var addressBar = new Border
            {
                Background = Br(30, 34, 48),
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(6, 4, 6, 6),
                Padding = new Thickness(8, 4, 8, 4)
            };
            addressBar.Child = new TextBlock
            {
                Text = "example.com", Foreground = Br(100, 105, 120),
                FontSize = 11, FontFamily = new FontFamily("Consolas")
            };
            var tabMockStack = new StackPanel();
            tabMockStack.Children.Add(tabRow);
            tabMockStack.Children.Add(addressBar);
            tabMock.Child = tabMockStack;
            p.Children.Add(tabMock);

            p.Children.Add(new TextBlock { Text = "Actual size:", FontSize = 11, Foreground = DimBrush, Margin = new Thickness(0, 0, 0, 4) });
            _actualPreview = new Image
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            };
            RenderOptions.SetBitmapScalingMode(_actualPreview, BitmapScalingMode.NearestNeighbor);
            p.Children.Add(_actualPreview);

            p.Children.Add(new TextBlock { Text = "Scaled:", FontSize = 11, Foreground = DimBrush, Margin = new Thickness(0, 0, 0, 4) });
            _scaledPreview = new Image
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 10)
            };
            RenderOptions.SetBitmapScalingMode(_scaledPreview, BitmapScalingMode.NearestNeighbor);
            p.Children.Add(_scaledPreview);

            p.Children.Add(Separator());

            // SHORTCUTS
            p.Children.Add(Header("SHORTCUTS"));
            string[] sc = { "P   Pen", "E   Eraser", "F   Fill", "I   Eyedropper", "^Z  Undo", "^Y  Redo" };
            foreach (var s in sc)
                p.Children.Add(new TextBlock
                {
                    Text = s, FontSize = 11, Foreground = DimBrush,
                    FontFamily = new FontFamily("Consolas"),
                    Margin = new Thickness(0, 1, 0, 1)
                });
        }

        /* ================================================================
         *  UI BUILDERS — Top Bar (tabs + export)
         * ================================================================ */

        void BuildExportButtons()
        {
            ExportPanel.Children.Clear();
            ExportPanel.Children.Add(MakeButton("Export .ico", DoExportICO));
            ExportPanel.Children.Add(MakeButton("Export .png", DoExportPNG));
        }

        void RebuildTabBar()
        {
            TabPanel.Children.Clear();
            for (int i = 0; i < _designs.Count; i++)
            {
                int idx = i;
                bool sel = idx == _activeIdx;

                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new TextBlock
                {
                    Text = _designs[i].Name,
                    Foreground = sel ? FgBrush : DimBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    FontSize = 13,
                    Margin = new Thickness(0, 0, 6, 0)
                });

                if (_designs.Count > 1)
                {
                    var closeBtn = new Border
                    {
                        Width = 20, Height = 20,
                        CornerRadius = new CornerRadius(4),
                        Cursor = Cursors.Hand,
                        Child = new TextBlock
                        {
                            Text = "\u00D7", Foreground = DimBrush, FontSize = 14,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    };
                    closeBtn.MouseEnter += (_, _) => { closeBtn.Background = MutedBrush; ((TextBlock)closeBtn.Child).Foreground = DangerBrush; };
                    closeBtn.MouseLeave += (_, _) => { closeBtn.Background = null; ((TextBlock)closeBtn.Child).Foreground = DimBrush; };
                    closeBtn.MouseLeftButtonDown += (_, e) => { e.Handled = true; RemoveDesign(idx); };
                    sp.Children.Add(closeBtn);
                }

                var tab = new Border
                {
                    Background = sel ? CardBrush : Brushes.Transparent,
                    CornerRadius = new CornerRadius(6),
                    Padding = new Thickness(12, 6, 8, 6),
                    Margin = new Thickness(2, 0, 2, 0),
                    Cursor = Cursors.Hand,
                    Child = sp
                };
                if (sel)
                    tab.BorderBrush = PrimaryBrush;

                tab.MouseEnter += (_, _) => { if (idx != _activeIdx) tab.Background = TabBgBrush; };
                tab.MouseLeave += (_, _) => { tab.Background = idx == _activeIdx ? CardBrush : Brushes.Transparent; };
                tab.MouseLeftButtonDown += (_, _) => SwitchDesign(idx);
                TabPanel.Children.Add(tab);
            }

            // [+] button
            if (_designs.Count < 16)
            {
                var plus = MakeButton("+", AddDesign);
                plus.Padding = new Thickness(10, 6, 10, 6);
                plus.Margin = new Thickness(4, 0, 0, 0);
                ((TextBlock)plus.Child).FontSize = 16;
                TabPanel.Children.Add(plus);
            }
        }

        /* ================================================================
         *  CANVAS — setup, render, interaction
         * ================================================================ */

        void SetupCanvas()
        {
            if (!IsLoaded) return;
            var d = Active;
            int sz = d.Size * CellPx;
            PixelCanvas.Width = sz;
            PixelCanvas.Height = sz;
            PixelCanvas.Children.Clear();

            // Remove old event handlers then re-add
            PixelCanvas.MouseLeftButtonDown -= Canvas_Down;
            PixelCanvas.MouseMove -= Canvas_Move;
            PixelCanvas.MouseLeftButtonUp -= Canvas_Up;
            PixelCanvas.MouseLeave -= Canvas_Leave;
            PixelCanvas.MouseLeftButtonDown += Canvas_Down;
            PixelCanvas.MouseMove += Canvas_Move;
            PixelCanvas.MouseLeftButtonUp += Canvas_Up;
            PixelCanvas.MouseLeave += Canvas_Leave;

            _cells = new Rectangle[d.Size, d.Size];
            for (int y = 0; y < d.Size; y++)
            {
                for (int x = 0; x < d.Size; x++)
                {
                    var r = new Rectangle { Width = CellPx, Height = CellPx };
                    Canvas.SetLeft(r, x * CellPx);
                    Canvas.SetTop(r, y * CellPx);
                    PixelCanvas.Children.Add(r);
                    _cells[y, x] = r;
                }
            }

            // Grid lines
            for (int i = 0; i <= d.Size; i++)
            {
                PixelCanvas.Children.Add(new Line
                {
                    X1 = i * CellPx, Y1 = 0, X2 = i * CellPx, Y2 = sz,
                    Stroke = GridLineBrush, StrokeThickness = 0.4,
                    SnapsToDevicePixels = true, IsHitTestVisible = false
                });
                PixelCanvas.Children.Add(new Line
                {
                    X1 = 0, Y1 = i * CellPx, X2 = sz, Y2 = i * CellPx,
                    Stroke = GridLineBrush, StrokeThickness = 0.4,
                    SnapsToDevicePixels = true, IsHitTestVisible = false
                });
            }

            // Hover highlight
            _hover = new Rectangle
            {
                Width = CellPx, Height = CellPx,
                Stroke = PrimaryBrush, StrokeThickness = 0.8,
                Fill = Brushes.Transparent,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            PixelCanvas.Children.Add(_hover);

            RefreshAllPixels();
            UpdatePreview();
        }

        void RefreshPixel(int x, int y)
        {
            if (_cells == null) return;
            var d = Active;
            if (x < 0 || x >= d.Size || y < 0 || y >= d.Size) return;
            var c = d.Pixels[y, x];
            _cells[y, x].Fill = c.A > 0
                ? GetBrush(c)
                : ((x + y) % 2 == 0 ? CheckLBrush : CheckDBrush);
        }

        void RefreshAllPixels()
        {
            var d = Active;
            for (int y = 0; y < d.Size; y++)
                for (int x = 0; x < d.Size; x++)
                    RefreshPixel(x, y);
        }

        void UpdatePreview()
        {
            if (_actualPreview == null || _scaledPreview == null) return;
            var d = Active;
            var bmp = new WriteableBitmap(d.Size, d.Size, 96, 96, PixelFormats.Bgra32, null);
            var px = new byte[d.Size * d.Size * 4];
            for (int y = 0; y < d.Size; y++)
            {
                for (int x = 0; x < d.Size; x++)
                {
                    int i = (y * d.Size + x) * 4;
                    var c = d.Pixels[y, x];
                    if (c.A > 0)
                    {
                        px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = c.A;
                    }
                    else
                    {
                        bool light = (x + y) % 2 == 0;
                        px[i] = (byte)(light ? 65 : 75);
                        px[i + 1] = (byte)(light ? 48 : 58);
                        px[i + 2] = (byte)(light ? 45 : 55);
                        px[i + 3] = 255;
                    }
                }
            }
            bmp.WritePixels(new Int32Rect(0, 0, d.Size, d.Size), px, d.Size * 4, 0);
            bmp.Freeze();

            _actualPreview.Source = bmp;
            _actualPreview.Width = d.Size;
            _actualPreview.Height = d.Size;

            int scaled = Math.Min(d.Size * 4, 176);
            _scaledPreview.Source = bmp;
            _scaledPreview.Width = scaled;
            _scaledPreview.Height = scaled;

            // Tab preview icon (16x16, no checkerboard — transparent bg)
            if (_tabPreviewIcon != null)
            {
                var tabBmp = new WriteableBitmap(16, 16, 96, 96, PixelFormats.Bgra32, null);
                var tabPx = new byte[16 * 16 * 4];
                for (int y = 0; y < 16; y++)
                {
                    for (int x = 0; x < 16; x++)
                    {
                        // Map 16x16 preview grid onto the design's actual size
                        int sx = x * d.Size / 16;
                        int sy = y * d.Size / 16;
                        int ti = (y * 16 + x) * 4;
                        var tc = d.Pixels[sy, sx];
                        if (tc.A > 0)
                        {
                            tabPx[ti] = tc.B; tabPx[ti + 1] = tc.G;
                            tabPx[ti + 2] = tc.R; tabPx[ti + 3] = tc.A;
                        }
                    }
                }
                tabBmp.WritePixels(new Int32Rect(0, 0, 16, 16), tabPx, 16 * 4, 0);
                tabBmp.Freeze();
                _tabPreviewIcon.Source = tabBmp;
            }
        }

        /* ================================================================
         *  DRAWING TOOLS
         * ================================================================ */

        static bool ColorsMatch(Color a, Color b)
        {
            if (a.A == 0 && b.A == 0) return true;
            return a == b;
        }

        void FloodFill(int sx, int sy, Color newCol)
        {
            var d = Active;
            Color target = d.Pixels[sy, sx];
            if (ColorsMatch(target, newCol)) return;

            var stack = new Stack<(int x, int y)>();
            stack.Push((sx, sy));
            while (stack.Count > 0)
            {
                var (x, y) = stack.Pop();
                if (x < 0 || x >= d.Size || y < 0 || y >= d.Size) continue;
                if (!ColorsMatch(d.Pixels[y, x], target)) continue;
                d.Pixels[y, x] = newCol;
                stack.Push((x + 1, y));
                stack.Push((x - 1, y));
                stack.Push((x, y + 1));
                stack.Push((x, y - 1));
            }
        }

        void SetPixel(int x, int y, Color c)
        {
            var d = Active;
            if (x >= 0 && x < d.Size && y >= 0 && y < d.Size)
                d.Pixels[y, x] = c;
        }

        void ApplyBrush(int cx, int cy, Color c)
        {
            int bs = Active.BrushSize;
            int off = (bs - 1) / 2; // offset so brush is centered on cursor
            for (int dy = 0; dy < bs; dy++)
                for (int dx = 0; dx < bs; dx++)
                    SetPixel(cx - off + dx, cy - off + dy, c);
        }

        void ApplyTool(int x, int y)
        {
            var d = Active;
            if (x < 0 || x >= d.Size || y < 0 || y >= d.Size) return;
            switch (d.Tool)
            {
                case Tool.Pen:        ApplyBrush(x, y, d.CurrentColor); break;
                case Tool.Eraser:     ApplyBrush(x, y, default); break;
                case Tool.Fill:       FloodFill(x, y, d.CurrentColor); break;
                case Tool.Eyedropper:
                    if (d.Pixels[y, x].A > 0) { d.CurrentColor = d.Pixels[y, x]; UpdateColorDisplay(); }
                    break;
            }
        }

        void RefreshBrushArea(int cx, int cy)
        {
            int bs = Active.BrushSize;
            int off = (bs - 1) / 2;
            for (int dy = 0; dy < bs; dy++)
                for (int dx = 0; dx < bs; dx++)
                    RefreshPixel(cx - off + dx, cy - off + dy);
        }

        void PlotLine(int x0, int y0, int x1, int y1)
        {
            int dx = Math.Abs(x1 - x0), sx = x0 < x1 ? 1 : -1;
            int dy = -Math.Abs(y1 - y0), sy = y0 < y1 ? 1 : -1;
            int err = dx + dy;
            while (true)
            {
                ApplyTool(x0, y0);
                RefreshBrushArea(x0, y0);
                if (x0 == x1 && y0 == y1) break;
                int e2 = 2 * err;
                if (e2 >= dy) { err += dy; x0 += sx; }
                if (e2 <= dx) { err += dx; y0 += sy; }
            }
        }

        /* ================================================================
         *  MOUSE HANDLERS
         * ================================================================ */

        (int px, int py) PixelAt(MouseEventArgs e)
        {
            var pos = e.GetPosition(PixelCanvas);
            int px = (int)(pos.X / CellPx);
            int py = (int)(pos.Y / CellPx);
            var d = Active;
            if (px < 0 || py < 0 || px >= d.Size || py >= d.Size) return (-1, -1);
            return (px, py);
        }

        void Canvas_Down(object sender, MouseButtonEventArgs e)
        {
            var (px, py) = PixelAt(e);
            if (px < 0) return;
            _drawing = true;
            _lastPx = px; _lastPy = py;
            PixelCanvas.CaptureMouse();

            ApplyTool(px, py);
            if (Active.Tool == Tool.Fill)
                RefreshAllPixels();
            else
                RefreshBrushArea(px, py);
            UpdatePreview();
        }

        void Canvas_Move(object sender, MouseEventArgs e)
        {
            var (px, py) = PixelAt(e);

            // Hover highlight — sized to match brush
            if (_hover != null)
            {
                if (px >= 0)
                {
                    int bs = Active.BrushSize;
                    int off = (bs - 1) / 2;
                    _hover.Width = bs * CellPx;
                    _hover.Height = bs * CellPx;
                    Canvas.SetLeft(_hover, (px - off) * CellPx);
                    Canvas.SetTop(_hover, (py - off) * CellPx);
                    _hover.Visibility = Visibility.Visible;
                    CoordLabel.Text = $"({px}, {py})";
                }
                else
                {
                    _hover.Visibility = Visibility.Collapsed;
                    CoordLabel.Text = "";
                }
            }

            if (!_drawing || px < 0) return;

            if (Active.Tool == Tool.Pen || Active.Tool == Tool.Eraser)
                PlotLine(_lastPx, _lastPy, px, py);
            else if (Active.Tool == Tool.Eyedropper)
                ApplyTool(px, py);

            _lastPx = px; _lastPy = py;
            UpdatePreview();
        }

        void Canvas_Up(object sender, MouseButtonEventArgs e)
        {
            if (!_drawing) return;
            _drawing = false;
            PixelCanvas.ReleaseMouseCapture();
            if (Active.Tool != Tool.Eyedropper)
                Active.PushHistory();
            UpdateUndoRedoState();
        }

        void Canvas_Leave(object sender, MouseEventArgs e)
        {
            if (_hover != null) _hover.Visibility = Visibility.Collapsed;
            CoordLabel.Text = "";
        }

        /* ================================================================
         *  DESIGN MANAGEMENT
         * ================================================================ */

        void AddDesign()
        {
            if (_designs.Count >= 16) return;
            _designs.Add(new Design($"Design {_designs.Count + 1}"));
            _activeIdx = _designs.Count - 1;
            _drawing = false;
            RebuildTabBar();
            SetupCanvas();
            UpdateAll();
        }

        void RemoveDesign(int idx)
        {
            if (_designs.Count <= 1) return;
            _designs.RemoveAt(idx);
            if (_activeIdx >= _designs.Count) _activeIdx = _designs.Count - 1;
            _drawing = false;
            RebuildTabBar();
            SetupCanvas();
            UpdateAll();
        }

        void SwitchDesign(int idx)
        {
            if (idx == _activeIdx || idx < 0 || idx >= _designs.Count) return;
            _activeIdx = idx;
            _drawing = false;
            RebuildTabBar();
            SetupCanvas();
            UpdateAll();
        }

        void ChangeSize(int newSize)
        {
            if (Active.Size == newSize) return;
            Active.Size = newSize;
            Active.Pixels = new Color[64, 64];
            Active.History.Clear();
            Active.HistIdx = -1;
            Active.PushHistory();
            _drawing = false;
            SetupCanvas();
            UpdateAll();
        }

        /* ================================================================
         *  ACTIONS
         * ================================================================ */

        void DoUndo()
        {
            if (!Active.CanUndo) return;
            Active.Undo();
            RefreshAllPixels();
            UpdatePreview();
            UpdateUndoRedoState();
        }

        void DoRedo()
        {
            if (!Active.CanRedo) return;
            Active.Redo();
            RefreshAllPixels();
            UpdatePreview();
            UpdateUndoRedoState();
        }

        void DoClear()
        {
            Active.Pixels = new Color[64, 64];
            Active.PushHistory();
            RefreshAllPixels();
            UpdatePreview();
            UpdateUndoRedoState();
        }

        /* ================================================================
         *  EXPORT
         * ================================================================ */

        WriteableBitmap CreateExportBitmap()
        {
            var d = Active;
            var bmp = new WriteableBitmap(d.Size, d.Size, 96, 96, PixelFormats.Bgra32, null);
            var px = new byte[d.Size * d.Size * 4];
            for (int y = 0; y < d.Size; y++)
                for (int x = 0; x < d.Size; x++)
                {
                    int i = (y * d.Size + x) * 4;
                    var c = d.Pixels[y, x];
                    px[i] = c.B; px[i + 1] = c.G; px[i + 2] = c.R; px[i + 3] = c.A;
                }
            bmp.WritePixels(new Int32Rect(0, 0, d.Size, d.Size), px, d.Size * 4, 0);
            return bmp;
        }

        void DoExportPNG()
        {
            var dlg = new SaveFileDialog
            {
                Filter = "PNG Files|*.png|All Files|*.*",
                FileName = $"favicon-{Active.Size}x{Active.Size}.png",
                DefaultExt = ".png"
            };
            if (dlg.ShowDialog() != true) return;
            var bmp = CreateExportBitmap();
            using var fs = new FileStream(dlg.FileName, FileMode.Create);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            enc.Save(fs);
        }

        void DoExportICO()
        {
            var dlg = new SaveFileDialog
            {
                Filter = "ICO Files|*.ico|All Files|*.*",
                FileName = "favicon.ico",
                DefaultExt = ".ico"
            };
            if (dlg.ShowDialog() != true) return;

            // PNG in memory
            var bmp = CreateExportBitmap();
            byte[] pngData;
            using (var ms = new MemoryStream())
            {
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp));
                enc.Save(ms);
                pngData = ms.ToArray();
            }

            // Write ICO
            using var fs = new FileStream(dlg.FileName, FileMode.Create);
            using var bw = new BinaryWriter(fs);
            bw.Write((ushort)0);                                            // reserved
            bw.Write((ushort)1);                                            // type
            bw.Write((ushort)1);                                            // count
            bw.Write((byte)(Active.Size >= 256 ? 0 : Active.Size));         // width
            bw.Write((byte)(Active.Size >= 256 ? 0 : Active.Size));         // height
            bw.Write((byte)0);                                              // palette
            bw.Write((byte)0);                                              // reserved
            bw.Write((ushort)1);                                            // planes
            bw.Write((ushort)32);                                           // bpp
            bw.Write((uint)pngData.Length);                                 // data size
            bw.Write((uint)22);                                             // offset
            bw.Write(pngData);
        }

        /* ================================================================
         *  KEYBOARD SHORTCUTS
         * ================================================================ */

        void OnKeyDown(object sender, KeyEventArgs e)
        {
            // Don't intercept keys when typing in the hex input
            if (_hexInput != null && _hexInput.IsFocused) return;

            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
            bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

            if (!ctrl)
            {
                switch (e.Key)
                {
                    case Key.P: Active.Tool = Tool.Pen; UpdateToolVisuals(); e.Handled = true; break;
                    case Key.E: Active.Tool = Tool.Eraser; UpdateToolVisuals(); e.Handled = true; break;
                    case Key.F: Active.Tool = Tool.Fill; UpdateToolVisuals(); e.Handled = true; break;
                    case Key.I: Active.Tool = Tool.Eyedropper; UpdateToolVisuals(); e.Handled = true; break;
                }
            }
            if (ctrl && !shift && e.Key == Key.Z) { DoUndo(); e.Handled = true; }
            if (ctrl && shift && e.Key == Key.Z) { DoRedo(); e.Handled = true; }
            if (ctrl && e.Key == Key.Y) { DoRedo(); e.Handled = true; }

            // Ctrl+1..9 switch tabs
            if (ctrl)
            {
                int num = e.Key - Key.D1;
                if (num >= 0 && num < _designs.Count) { SwitchDesign(num); e.Handled = true; }
            }
        }

        /* ================================================================
         *  UI SYNC
         * ================================================================ */

        void UpdateAll()
        {
            UpdateToolVisuals();
            UpdateBrushButtons();
            UpdateColorDisplay();
            UpdateSizeButtons();
            UpdateUndoRedoState();
            UpdatePreview();
        }

        void UpdateBrushButtons()
        {
            for (int i = 0; i < 5; i++)
            {
                bool sel = Active.BrushSize == i + 1;
                _brushBtns[i].Background = sel ? PrimaryBrush : CardBrush;
                if (_brushBtns[i].Child is TextBlock tb)
                    tb.Foreground = sel ? BgBrush : FgBrush;
            }
        }

        void UpdateHoverSize()
        {
            if (_hover == null) return;
            int bs = Active.BrushSize;
            _hover.Width = bs * CellPx;
            _hover.Height = bs * CellPx;
        }

        void UpdateToolVisuals()
        {
            for (int i = 0; i < 4; i++)
            {
                bool sel = Active.Tool == (Tool)i;
                _toolBtns[i].Background = sel ? PrimaryBrush : CardBrush;
                if (_toolBtns[i].Child is TextBlock tb)
                    tb.Foreground = sel ? BgBrush : FgBrush;
            }
        }

        void UpdateColorDisplay()
        {
            var c = Active.CurrentColor;
            if (_colorSwatch != null) _colorSwatch.Background = GetBrush(c);
            if (_hexInput != null && !_hexInput.IsFocused)
            {
                _hexUpdating = true;
                _hexInput.Text = $"#{c.R:X2}{c.G:X2}{c.B:X2}";
                _hexUpdating = false;
            }
            if (_slR != null) _slR.Value = c.R;
            if (_slG != null) _slG.Value = c.G;
            if (_slB != null) _slB.Value = c.B;
        }

        void OnSliderChanged()
        {
            if (_slR == null || _slG == null || _slB == null) return;
            Active.CurrentColor = Color.FromRgb(_slR.Value, _slG.Value, _slB.Value);
            if (_colorSwatch != null) _colorSwatch.Background = GetBrush(Active.CurrentColor);
            if (_hexInput != null)
            {
                _hexUpdating = true;
                _hexInput.Text = $"#{Active.CurrentColor.R:X2}{Active.CurrentColor.G:X2}{Active.CurrentColor.B:X2}";
                _hexUpdating = false;
            }
        }

        void ApplyHexInput()
        {
            if (_hexInput == null || _hexUpdating) return;
            string hex = _hexInput.Text.Trim();
            if (!hex.StartsWith("#")) hex = "#" + hex;
            if (hex.Length == 4) // #RGB shorthand → #RRGGBB
                hex = $"#{hex[1]}{hex[1]}{hex[2]}{hex[2]}{hex[3]}{hex[3]}";
            if (hex.Length != 7) return;
            try
            {
                byte r = Convert.ToByte(hex.Substring(1, 2), 16);
                byte g = Convert.ToByte(hex.Substring(3, 2), 16);
                byte b = Convert.ToByte(hex.Substring(5, 2), 16);
                Active.CurrentColor = Color.FromRgb(r, g, b);
                UpdateColorDisplay();
            }
            catch { /* invalid hex — ignore */ }
        }

        void UpdateSizeButtons()
        {
            int[] sizes = { 16, 32, 48, 64 };
            for (int i = 0; i < 4; i++)
            {
                bool sel = Active.Size == sizes[i];
                _sizeBtns[i].Background = sel ? PrimaryBrush : CardBrush;
                if (_sizeBtns[i].Child is TextBlock tb)
                    tb.Foreground = sel ? BgBrush : FgBrush;
            }
        }

        void UpdateUndoRedoState()
        {
            if (_btnUndo != null) _btnUndo.Opacity = Active.CanUndo ? 1.0 : 0.4;
            if (_btnRedo != null) _btnRedo.Opacity = Active.CanRedo ? 1.0 : 0.4;
        }
    }
}
