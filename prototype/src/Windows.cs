using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;

namespace IrohaLog
{
    // 桌宠本体：透明、无边框、置顶、不进任务栏、可拖动、可缩放
    internal class PetWindow : Window
    {
        public event EventHandler Clicked;

        public const double BaseW = 256;
        public const double BaseH = 261;
        private const double PillH = 26;

        private readonly Image sprite;
        private readonly Border statusBar;
        private readonly Border dot;
        private readonly TextBlock statusText;
        private readonly ScaleTransform breath;
        private BitmapImage teaPose;
        private BitmapImage bookPose;
        private double scale = 0.5;

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT { public int X; public int Y; }

        [DllImport("user32.dll")]
        private static extern bool GetCursorPos(out POINT p);

        public PetWindow(double initialScale)
        {
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Topmost = true;
            ShowInTaskbar = false;
            ResizeMode = ResizeMode.NoResize;
            UseLayoutRounding = true;

            Grid root = new Grid();

            sprite = new Image();
            teaPose = LoadPose("iroha-tea-v1.png");
            bookPose = LoadPose("iroha-book-v1.png");   // 有就切，没有就退回呼吸差异
            sprite.Source = teaPose;
            sprite.Stretch = Stretch.Uniform;
            sprite.HorizontalAlignment = HorizontalAlignment.Center;
            sprite.VerticalAlignment = VerticalAlignment.Top;
            breath = new ScaleTransform(1, 1);
            sprite.RenderTransform = breath;
            sprite.RenderTransformOrigin = new Point(0.5, 1.0);   // 脚底为锚点
            RenderOptions.SetBitmapScalingMode(sprite, BitmapScalingMode.HighQuality);
            root.Children.Add(sprite);

            // 记账中的计时牌：暗底、亮点、等宽数字感
            StackPanel pillRow = new StackPanel();
            pillRow.Orientation = Orientation.Horizontal;
            pillRow.VerticalAlignment = VerticalAlignment.Center;

            dot = new Border();
            dot.Width = 5;
            dot.Height = 5;
            dot.CornerRadius = new CornerRadius(3);
            dot.Background = Theme.B(Theme.CoralC);
            dot.Margin = new Thickness(0, 0, 5, 0);
            dot.VerticalAlignment = VerticalAlignment.Center;
            DoubleAnimation blink = new DoubleAnimation(1.0, 0.25, TimeSpan.FromSeconds(0.9));
            blink.AutoReverse = true;
            blink.RepeatBehavior = RepeatBehavior.Forever;
            dot.BeginAnimation(OpacityProperty, blink);
            pillRow.Children.Add(dot);

            statusText = Theme.T("", 10.5, Theme.PaperC, false);
            statusText.VerticalAlignment = VerticalAlignment.Center;
            pillRow.Children.Add(statusText);

            statusBar = new Border();
            statusBar.CornerRadius = new CornerRadius(9);
            statusBar.Padding = new Thickness(8, 2, 9, 3);
            statusBar.Background = Theme.B(Color.FromArgb(0xF0, 0x20, 0x2A, 0x35));
            statusBar.HorizontalAlignment = HorizontalAlignment.Center;
            statusBar.VerticalAlignment = VerticalAlignment.Bottom;
            statusBar.Margin = new Thickness(0, 0, 0, 2);
            statusBar.Visibility = Visibility.Collapsed;
            statusBar.Child = pillRow;
            root.Children.Add(statusBar);

            Content = root;

            ApplyScale(initialScale);
            SetRunning(false);
        }

        public double ScaleValue
        {
            get { return scale; }
        }

        public void ApplyScale(double s)
        {
            scale = s;
            sprite.Width = BaseW * s;
            sprite.Height = BaseH * s;
            Width = Math.Max(BaseW * s, 100);
            Height = BaseH * s + PillH;
        }

        internal static Stream OpenStream(string name)
        {
            System.Reflection.Assembly asm = System.Reflection.Assembly.GetExecutingAssembly();
            Stream st = asm.GetManifestResourceStream(name);
            if (st != null) { return st; }
            string[] names = asm.GetManifestResourceNames();
            for (int i = 0; i < names.Length; i++)
            {
                if (names[i].EndsWith(name, StringComparison.OrdinalIgnoreCase))
                {
                    return asm.GetManifestResourceStream(names[i]);
                }
            }
            return null;
        }

        internal static Stream OpenPetStream()
        {
            return OpenStream("iroha-tea-v1.png");
        }

        private static BitmapImage LoadPose(string name)
        {
            using (Stream st = OpenStream(name))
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

        // 记账中：换姿势（有第二张图就换），并且把呼吸节奏变快——静止和"在跑"必须一眼可分
        public void SetRunning(bool running)
        {
            sprite.Source = (running && bookPose != null) ? bookPose : teaPose;

            DoubleAnimation a = new DoubleAnimation(
                1.0,
                running ? 1.020 : 1.010,
                TimeSpan.FromSeconds(running ? 0.85 : 3.2));
            a.AutoReverse = true;
            a.RepeatBehavior = RepeatBehavior.Forever;
            breath.BeginAnimation(ScaleTransform.ScaleYProperty, a);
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

        // 用系统的移动循环拖动（比逐帧改 Left/Top 顺滑得多），松手后按位移判断是"点击"还是"拖动"
        protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
        {
            base.OnMouseLeftButtonDown(e);

            POINT before;
            GetCursorPos(out before);
            Program.Log("pet mouse down at " + before.X + "," + before.Y);

            try { DragMove(); }
            catch (InvalidOperationException ex) { Program.Log("dragmove threw: " + ex.Message); }

            POINT after;
            GetCursorPos(out after);
            Program.Log("drag end delta=" + (after.X - before.X) + "," + (after.Y - before.Y));

            if (Math.Abs(after.X - before.X) < 4 && Math.Abs(after.Y - before.Y) < 4)
            {
                if (Clicked != null) { Clicked(this, EventArgs.Empty); }
            }
        }
    }

    // 便笺 / 面板：卡片式浮窗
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
            g.RowDefinitions.Add(new RowDefinition());
            g.RowDefinitions.Add(new RowDefinition());

            TextBlock name = Theme.T(r.Started.ToString("HH:mm") + "　" + r.Project, 14, Theme.InkC, false);
            Grid.SetColumn(name, 0);
            Grid.SetRow(name, 0);
            g.Children.Add(name);

            TextBlock dur = Theme.T(Fmt(r.Seconds), 12, Theme.MutedC, false);
            dur.VerticalAlignment = VerticalAlignment.Top;
            Grid.SetColumn(dur, 1);
            Grid.SetRow(dur, 0);
            g.Children.Add(dur);

            if (!string.IsNullOrEmpty(r.Note))
            {
                TextBlock note = Theme.T("「" + r.Note + "」", 12, Theme.MutedC, false);
                note.Margin = new Thickness(0, 2, 0, 0);
                note.HorizontalAlignment = HorizontalAlignment.Left;
                Grid.SetColumn(note, 0);
                Grid.SetRow(note, 1);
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
