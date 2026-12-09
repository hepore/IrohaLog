using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace IrohaLog
{
    // 桌宠本体：透明、无边框、置顶、不进任务栏、可拖动
    internal class PetWindow : Window
    {
        public event EventHandler Clicked;

        private TextBlock statusText;
        private Border statusBar;
        private Point downPoint;
        private Point origin;
        private bool dragging;
        private bool moved;

        public PetWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            Width = 256;
            Height = 300;
            UseLayoutRounding = true;

            Grid root = new Grid();

            Image img = new Image();
            img.Source = LoadPet();
            img.Width = 256;
            img.Height = 261;
            img.Stretch = Stretch.Uniform;
            img.HorizontalAlignment = HorizontalAlignment.Center;
            img.VerticalAlignment = VerticalAlignment.Top;
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            root.Children.Add(img);

            statusBar = new Border();
            statusBar.CornerRadius = new CornerRadius(10);
            statusBar.Padding = new Thickness(10, 3, 10, 4);
            statusBar.Background = Theme.B(Color.FromArgb(0xE6, 0x20, 0x2A, 0x35));
            statusBar.HorizontalAlignment = HorizontalAlignment.Center;
            statusBar.VerticalAlignment = VerticalAlignment.Bottom;
            statusBar.Margin = new Thickness(0, 0, 0, 6);
            statusBar.Visibility = Visibility.Collapsed;
            statusText = Theme.T("", 11.5, Theme.PaperC, false);
            statusBar.Child = statusText;
            root.Children.Add(statusBar);

            Content = root;
        }

        internal static Stream OpenPetStream()
        {
            System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
            Stream st = asm.GetManifestResourceStream("iroha-tea-v1.png");
            if (st != null) { return st; }
            string[] names = asm.GetManifestResourceNames();
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i].EndsWith("iroha-tea-v1.png", StringComparison.OrdinalIgnoreCase))
                {
                    return asm.GetManifestResourceStream(names[i]);
                }
            }
            return null;
        }

        private static BitmapImage LoadPet()
        {
            using (Stream st = OpenPetStream())
            {
                if (st == null) { return null; }
                BitmapImage bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.StreamSource = st;
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.EndInit();
                return bmp;
            }
        }

        public void SetStatus(string s)
        {
            if (string.IsNullOrEmpty(s))
            {
                statusBar.Visibility = Visibility.Collapsed;
            }
            else
            {
                statusText.Text = s;
                statusBar.Visibility = Visibility.Visible;
            }
        }

        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);
            downPoint = e.GetPosition(this);
            origin = new Point(Left, Top);
            dragging = true;
            moved = false;
            CaptureMouse();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) { return; }
            Point p = e.GetPosition(this);
            if (!moved)
            {
                if (Math.Abs(p.X - downPoint.X) < 4 && Math.Abs(p.Y - downPoint.Y) < 4) { return; }
                moved = true;
            }
            Left = origin.X + (p.X - downPoint.X);
            Top = origin.Y + (p.Y - downPoint.Y);
        }

        protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonUp(e);
            if (!dragging) { return; }
            dragging = false;
            ReleaseMouseCapture();
            if (!moved && Clicked != null) { Clicked(this, EventArgs.Empty); }
        }
    }

    // 便笺 / 面板：卡片式浮窗，靠近手侧
    internal class CardWindow : Window
    {
        public CardWindow()
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            SizeToContent = SizeToContent.WidthAndHeight;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;
        }

        public void SetCard(UIElement card)
        {
            Border pad = new Border();
            pad.Margin = new Thickness(16);
            pad.Child = card;
            Content = pad;
        }
    }

    // 环境播报 / 她的回应
    internal class BubbleWindow : CardWindow
    {
        public BubbleWindow(string text)
        {
            TextBlock t = Theme.T(text, 12.5, Theme.InkC, false);
            t.MaxWidth = 226;
            SetCard(Theme.Card(t));
        }
    }

    // 账本：目前只读
    internal class LedgerWindow : Window
    {
        public LedgerWindow()
        {
            Title = "账本 · IrohaLog";
            Width = 460;
            Height = 560;
            Background = Theme.B(Theme.PaperC);
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            FontFamily = Theme.UiFont;

            StackPanel panel = new StackPanel();
            panel.Margin = new Thickness(24, 20, 24, 24);

            List<Record> all = Store.Load();
            if (all.Count == 0)
            {
                panel.Children.Add(Theme.T("这页还空着。", 15, Theme.MutedC, false));
            }
            else
            {
                Dictionary<string, List<Record>> byDay = new Dictionary<string, List<Record>>();
                for (int i = 0; i < all.Count; i++)
                {
                    Record r = all[i];
                    if (!byDay.ContainsKey(r.Day)) { byDay[r.Day] = new List<Record>(); }
                    byDay[r.Day].Add(r);
                }
                List<string> days = new List<string>(byDay.Keys);
                days.Sort();
                days.Reverse();

                for (int d = 0; d < days.Count; d++)
                {
                    string day = days[d];
                    TextBlock head = Theme.T(day, 12, Theme.MutedC, true);
                    head.Margin = new Thickness(0, d == 0 ? 0 : 18, 0, 8);
                    panel.Children.Add(head);

                    List<Record> rs = byDay[day];
                    rs.Sort(delegate (Record a, Record b) { return a.Started.CompareTo(b.Started); });
                    int total = 0;
                    for (int i = 0; i < rs.Count; i++)
                    {
                        Record r = rs[i];
                        total += r.Seconds;
                        panel.Children.Add(Row(r));
                    }
                    TextBlock sum = Theme.T("累计 " + Fmt(total), 11.5, Theme.MutedC, false);
                    sum.Margin = new Thickness(0, 6, 0, 0);
                    sum.HorizontalAlignment = HorizontalAlignment.Right;
                    panel.Children.Add(sum);
                }
            }

            ScrollViewer sv = new ScrollViewer();
            sv.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            sv.Content = panel;
            Content = sv;
        }

        private static UIElement Row(Record r)
        {
            Grid g = new Grid();
            g.Margin = new Thickness(0, 0, 0, 8);
            ColumnDefinition c0 = new ColumnDefinition();
            c0.Width = new GridLength(1, GridUnitType.Star);
            ColumnDefinition c1 = new ColumnDefinition();
            c1.Width = GridLength.Auto;
            g.ColumnDefinitions.Add(c0);
            g.ColumnDefinitions.Add(c1);

            TextBlock name = Theme.T(r.Started.ToString("HH:mm") + "　" + r.Project, 14, Theme.InkC, false);
            Grid.SetColumn(name, 0);
            g.Children.Add(name);

            TextBlock dur = Theme.T(Fmt(r.Seconds), 12, Theme.MutedC, false);
            dur.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(dur, 1);
            g.Children.Add(dur);

            if (!string.IsNullOrEmpty(r.Note))
            {
                TextBlock note = Theme.T("「" + r.Note + "」", 12, Theme.MutedC, false);
                note.Margin = new Thickness(0, 2, 0, 0);
                note.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetColumn(note, 0);
                Grid.SetRow(note, 1);
                g.RowDefinitions.Add(new RowDefinition());
                g.RowDefinitions.Add(new RowDefinition());
                Grid.SetRow(name, 0);
                Grid.SetRow(dur, 0);
                g.Children.Add(note);
            }

            return g;
        }

        public static string Fmt(int seconds)
        {
            if (seconds < 60) { return seconds + " 秒"; }
            int m = seconds / 60;
            if (m < 60) { return m + " 分钟"; }
            return (m / 60) + " 小时 " + (m % 60) + " 分";
        }
    }
}
