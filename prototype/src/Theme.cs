using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace IrohaLog
{
    // 配色取自 docs/ART_DIRECTION.md 第 4 节
    internal static class Theme
    {
        public static readonly Color InkC = Color.FromRgb(0x20, 0x2A, 0x35);   // 墨蓝黑
        public static readonly Color PaperC = Color.FromRgb(0xFB, 0xF7, 0xEF); // 暖白纸
        public static readonly Color LineC = Color.FromRgb(0xE3, 0xDA, 0xC7);
        public static readonly Color MutedC = Color.FromRgb(0x78, 0x74, 0x6B);
        public static readonly Color CoralC = Color.FromRgb(0xC8, 0x5F, 0x55);
        public static readonly Color BrassC = Color.FromRgb(0xB3, 0x8A, 0x58);

        public static readonly FontFamily UiFont = new FontFamily("Microsoft YaHei UI");

        public static SolidColorBrush B(Color c)
        {
            return new SolidColorBrush(c);
        }

        public static TextBlock T(string text, double size, Color c, bool bold)
        {
            TextBlock t = new TextBlock();
            t.Text = text;
            t.FontFamily = UiFont;
            t.FontSize = size;
            t.Foreground = B(c);
            t.TextWrapping = TextWrapping.Wrap;
            if (bold) { t.FontWeight = FontWeights.SemiBold; }
            return t;
        }

        public static TextBlock Muted(string text, double size)
        {
            return T(text, size, MutedC, false);
        }

        public static Border Card(UIElement child)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(12);
            b.Padding = new Thickness(18, 15, 18, 15);
            b.Background = B(PaperC);
            b.BorderBrush = B(LineC);
            b.BorderThickness = new Thickness(1);
            DropShadowEffect e = new DropShadowEffect();
            e.BlurRadius = 18;
            e.ShadowDepth = 2;
            e.Direction = 270;
            e.Opacity = 0.20;
            e.Color = Color.FromRgb(0x33, 0x2B, 0x22);
            b.Effect = e;
            b.Child = child;
            return b;
        }

        public static Border Btn(string text, bool primary, Action onClick)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(8);
            b.Padding = new Thickness(13, 6, 13, 6);
            b.Cursor = Cursors.Hand;
            b.Background = primary ? (Brush)B(InkC) : Brushes.Transparent;
            b.BorderBrush = primary ? (Brush)B(InkC) : (Brush)B(Color.FromArgb(0x50, 0x20, 0x2A, 0x35));
            b.BorderThickness = new Thickness(1);
            b.Child = T(text, 12.5, primary ? PaperC : InkC, true);
            b.MouseEnter += delegate { b.Opacity = 0.86; };
            b.MouseLeave += delegate { b.Opacity = 1.0; };
            b.MouseLeftButtonUp += delegate { if (onClick != null) { onClick(); } };
            return b;
        }

        public static Border Chip(string text)
        {
            Border b = new Border();
            b.CornerRadius = new CornerRadius(6);
            b.Padding = new Thickness(7, 2, 7, 3);
            b.Background = B(Color.FromArgb(0x1F, 0xB3, 0x8A, 0x58));
            b.HorizontalAlignment = HorizontalAlignment.Left;
            b.Child = T(text, 11, Color.FromRgb(0x8A, 0x67, 0x3E), false);
            return b;
        }

        public static FrameworkElement Gap(double h)
        {
            Border b = new Border();
            b.Height = h;
            return b;
        }

        public static FrameworkElement HGap(double w)
        {
            Border b = new Border();
            b.Width = w;
            return b;
        }

        public static StackPanel Col(params UIElement[] items)
        {
            StackPanel p = new StackPanel();
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] != null) { p.Children.Add(items[i]); }
            }
            return p;
        }

        public static StackPanel Row(params UIElement[] items)
        {
            StackPanel p = new StackPanel();
            p.Orientation = Orientation.Horizontal;
            p.HorizontalAlignment = HorizontalAlignment.Left;
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] != null) { p.Children.Add(items[i]); }
            }
            return p;
        }
    }
}
