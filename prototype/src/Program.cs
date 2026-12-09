using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;

namespace IrohaLog
{
    public static class Program
    {
        public static void Log(string msg)
        {
            try
            {
                File.AppendAllText(
                    Path.Combine(Store.DataDir(), "run.log"),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " + msg + "\r\n");
            }
            catch { }
        }

        [STAThread]
        public static void Main(string[] args)
        {
            Log("--- launch ---");

            AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e)
            {
                Log("FATAL: " + e.ExceptionObject);
            };

            bool createdNew;
            Mutex mutex = new Mutex(true, "IrohaLogPrototype_SingleInstance", out createdNew);
            if (!createdNew)
            {
                Log("already running, exit");
                return;
            }

            Application app = new Application();
            app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
            app.DispatcherUnhandledException += delegate (object s, DispatcherUnhandledExceptionEventArgs e)
            {
                Log("DISPATCHER: " + e.Exception);
                e.Handled = true;
            };

            Core core = new Core(app, args);
            try
            {
                core.Start();
                Log("started");
                app.Run();
                Log("run loop exited");
            }
            catch (Exception ex)
            {
                Log("START FAILED: " + ex);
            }
            finally
            {
                core.Dispose();
            }

            GC.KeepAlive(mutex);
        }
    }

    // 状态机 + 提醒调度 + 计时。一句话：把所有原型规则塞进最小可运行版本。
    internal class Core : IDisposable
    {
        private enum Phase { Idle, Running, Paused, Posture }

        private readonly Application app;
        private readonly bool openLedgerOnStart;

        private PetWindow pet;
        private CardWindow card;
        private BubbleWindow bubble;
        private LedgerWindow ledger;
        private TextBox noteBox;

        private DispatcherTimer beat;
        private DispatcherTimer bubbleTimer;
        private System.Windows.Forms.NotifyIcon tray;
        private List<System.Windows.Forms.ToolStripMenuItem> sizeItems;

        private Phase phase = Phase.Idle;
        private DateTime nextAmbient = DateTime.MaxValue;
        private DateTime nextPosture = DateTime.MaxValue;

        private DateTime sessionStart;
        private DateTime pauseStart;
        private TimeSpan pausedTotal = TimeSpan.Zero;
        private string projectName = "";
        private int projectIndex = 0;
        private int swapUsed = 0;
        private bool fast = false;
        private Record pending = null;

        private readonly Random rnd = new Random();

        private static readonly string[] Projects = { "画台灯", "那本小说", "练一首老歌" };
        private static readonly string[] Steps = { "先翻到上次那一页", "打开文档，把上一版最后一句读一遍", "把琴拿出来，调个音" };
        private static readonly string[] Quotes = { "灯罩左边那道反光太直", "这个月想把它压到八万字", "这首歌副歌一直唱不上去" };
        private static readonly string[] Ambient = {
            "三点了。",
            "外面风挺大的。",
            "这杯茶，我已经续到认不出第一泡了。",
            "……你就这么看着我？",
            "也行吧。反正你开心就好。",
            "今天下雨，别出门了。"
        };
        private static readonly string[] PickerHints = { "画台灯", "那本小说", "练一首老歌" };

        public Core(Application app, string[] args)
        {
            this.app = app;
            this.openLedgerOnStart = Array.IndexOf(args, "--ledger") >= 0;
        }

        public void Start()
        {
            pet = new PetWindow(Settings.Scale());
            pet.Clicked += OnPetClick;

            AnchorPet();
            pet.Show();

            beat = new DispatcherTimer();
            beat.Interval = TimeSpan.FromSeconds(1);
            beat.Tick += OnBeat;
            beat.Start();

            bubbleTimer = new DispatcherTimer();
            bubbleTimer.Tick += delegate
            {
                bubbleTimer.Stop();
                CloseBubble();
            };

            ScheduleAmbient();
            SchedulePosture();
            BuildTray();

            if (openLedgerOnStart) { OpenLedger(); }
        }

        // ---------- 提醒调度 ----------

        private void ScheduleAmbient()
        {
            int sec = fast ? rnd.Next(20, 45) : rnd.Next(12 * 60, 20 * 60);
            nextAmbient = DateTime.Now.AddSeconds(sec);
        }

        private void SchedulePosture()
        {
            int sec = fast ? rnd.Next(70, 110) : 40 * 60;
            nextPosture = DateTime.Now.AddSeconds(sec);
        }

        private bool CanInterrupt()
        {
            return phase == Phase.Idle && card == null && bubble == null;
        }

        private void OnBeat(object sender, EventArgs e)
        {
            if (phase == Phase.Running)
            {
                pet.SetStatus(projectName + " · " + Clock(ElapsedSeconds()));
            }

            DateTime now = DateTime.Now;
            if (now >= nextPosture && CanInterrupt()) { FirePosture(); }
            else if (now >= nextAmbient && CanInterrupt()) { FireAmbient(); }
        }

        private void FireAmbient()
        {
            Say(Ambient[rnd.Next(Ambient.Length)], 8);
            ScheduleAmbient();
        }

        private void FirePosture()
        {
            phase = Phase.Posture;
            nextPosture = DateTime.MaxValue;
            Say("47 分钟了。起来走两步吧，我懒得说你第二次。", 0);
        }

        // ---------- 点击语义（D41）----------

        private void OnPetClick(object sender, EventArgs e)
        {
            Program.Log("pet click, phase=" + phase + " card=" + (card != null) + " bubble=" + (bubble != null));
            if (phase == Phase.Posture)
            {
                CloseBubble();
                phase = Phase.Idle;
                SchedulePosture();
                return;
            }
            if (bubble != null) { CloseBubble(); return; }
            if (card != null) { CloseCard(); return; }

            if (phase == Phase.Running || phase == Phase.Paused) { ShowControl(); }
            else { ShowOffer(); }
        }

        // ---------- 派工 ----------

        private void ShowOffer()
        {
            swapUsed = 0;
            OpenCard(BuildOffer(projectIndex, false));
        }

        private void SwapOffer()
        {
            if (swapUsed >= 1) { return; }
            swapUsed++;
            projectIndex = (projectIndex + 1) % Projects.Length;
            OpenCard(BuildOffer(projectIndex, true));
        }

        private Border BuildOffer(int i, bool usedSwap)
        {
            StackPanel p = new StackPanel();
            p.Width = 286;

            p.Children.Add(Theme.T(Projects[i], 17, Theme.InkC, true));
            p.Children.Add(Theme.Gap(6));
            p.Children.Add(Theme.T(Steps[i], 13, Theme.MutedC, false));
            p.Children.Add(Theme.Gap(10));
            p.Children.Add(Theme.T("你上次写下「" + Quotes[i] + "」", 12, Theme.MutedC, false));
            p.Children.Add(Theme.Gap(10));
            p.Children.Add(Theme.Chip("约 20 分钟"));
            p.Children.Add(Theme.Gap(14));

            Border primary = Theme.Btn("就这么办", true, AcceptOffer);
            Border swap = Theme.Btn("换一个", false, SwapOffer);
            Border pick = Theme.Btn("我自己选", false, ShowPicker);
            if (usedSwap)
            {
                swap.IsEnabled = false;
                swap.Opacity = 0.35;
            }

            p.Children.Add(Theme.Row(primary, Theme.HGap(8), swap, Theme.HGap(8), pick));
            return Theme.Card(p);
        }

        private void ShowPicker()
        {
            StackPanel p = new StackPanel();
            p.Width = 240;
            p.Children.Add(Theme.T("挑一件", 14, Theme.InkC, true));
            p.Children.Add(Theme.Gap(10));

            for (int i = 0; i < PickerHints.Length; i++)
            {
                int idx = i;
                Border b = Theme.Btn(PickerHints[i], false, delegate
                {
                    projectIndex = idx;
                    OpenCard(BuildOffer(idx, swapUsed > 0));
                });
                b.Margin = new Thickness(0, 0, 0, 6);
                b.HorizontalAlignment = HorizontalAlignment.Stretch;
                p.Children.Add(b);
            }

            p.Children.Add(Theme.Gap(4));
            p.Children.Add(Theme.Btn("返回", false, delegate { OpenCard(BuildOffer(projectIndex, swapUsed > 0)); }));
            OpenCard(Theme.Card(p));
        }

        private void AcceptOffer()
        {
            projectName = Projects[projectIndex];
            sessionStart = DateTime.Now;
            pausedTotal = TimeSpan.Zero;
            phase = Phase.Running;

            CloseCard();
            pet.SetStatus(projectName + " · 00:00");
            pet.SetRunning(true);
            Say("行，那你去吧。我在这儿。", 5);

            // 时光内不播报，结束后重新起算，避免一结束就立刻弹提醒
            ScheduleAmbient();
            SchedulePosture();
        }

        // ---------- 计时 ----------

        private int ElapsedSeconds()
        {
            DateTime endRef = (phase == Phase.Paused) ? pauseStart : DateTime.Now;
            TimeSpan t = endRef - sessionStart - pausedTotal;
            int s = (int)t.TotalSeconds;
            return s < 0 ? 0 : s;
        }

        private void ShowControl()
        {
            StackPanel p = new StackPanel();
            p.Width = 248;

            p.Children.Add(Theme.T(projectName, 15, Theme.InkC, true));
            p.Children.Add(Theme.Gap(4));
            p.Children.Add(Theme.Muted("已记 " + Clock(ElapsedSeconds()), 12));
            p.Children.Add(Theme.Gap(14));

            Border end = Theme.Btn("结 束", true, EndSession);
            Border pause = Theme.Btn(phase == Phase.Paused ? "继 续" : "暂 停", false, TogglePause);
            p.Children.Add(Theme.Row(end, Theme.HGap(8), pause));

            OpenCard(Theme.Card(p));
        }

        private void TogglePause()
        {
            if (phase == Phase.Running)
            {
                pauseStart = DateTime.Now;
                phase = Phase.Paused;
                pet.SetStatus("暂停 · " + Clock(ElapsedSeconds()));
            }
            else if (phase == Phase.Paused)
            {
                pausedTotal += DateTime.Now - pauseStart;
                phase = Phase.Running;
            }
            CloseCard();
            ShowControl();
        }

        private void EndSession()
        {
            int secs = ElapsedSeconds();
            DateTime started = sessionStart;
            string name = projectName;

            pending = new Record();
            pending.Day = Store.DayKey(started);
            pending.Started = started;
            pending.Project = name;
            pending.Seconds = secs;
            pending.Note = "";

            phase = Phase.Idle;
            CloseCard();
            pet.SetStatus("");
            pet.SetRunning(false);
            ShowNoteCard(secs);

            ScheduleAmbient();
            SchedulePosture();
        }

        private void ShowNoteCard(int secs)
        {
            StackPanel p = new StackPanel();
            p.Width = 276;

            p.Children.Add(Theme.T("已记 " + LedgerWindow.Fmt(secs), 14, Theme.InkC, true));
            p.Children.Add(Theme.Gap(6));
            p.Children.Add(Theme.Muted("给下次的自己留句话（可空）", 11.5));
            p.Children.Add(Theme.Gap(6));

            TextBox box = new TextBox();
            box.FontFamily = Theme.UiFont;
            box.FontSize = 12.5;
            box.Padding = new Thickness(6, 5, 6, 5);
            box.BorderBrush = Theme.B(Theme.LineC);
            box.Margin = new Thickness(0, 0, 0, 12);
            p.Children.Add(box);

            Border save = Theme.Btn("保存", true, delegate { SaveNote(true); });
            Border skip = Theme.Btn("直接关掉", false, delegate { SaveNote(false); });
            p.Children.Add(Theme.Row(save, Theme.HGap(8), skip));

            // 注意顺序：OpenCard 内部会 CloseCard()，那会把 noteBox 清空，
            // 所以必须在这之后再持有输入框引用。
            OpenCard(Theme.Card(p));
            noteBox = box;
        }

        private void SaveNote(bool withNote)
        {
            if (pending != null)
            {
                if (withNote && noteBox != null) { pending.Note = noteBox.Text.Trim(); }
                Store.Append(pending);
                pending = null;
            }
            noteBox = null;
            CloseCard();
            Say("嗯，不错。记下了。", 5);
        }

        // ---------- 浮窗 ----------

        private void OpenCard(UIElement content)
        {
            OpenCard(content, false);
        }

        private void OpenCard(UIElement content, bool activate)
        {
            CloseCard();
            CardWindow w = new CardWindow();
            w.ShowActivated = activate;
            w.SetCard(content);
            w.Show();
            if (activate) { w.Activate(); }
            w.UpdateLayout();
            PlaceBesidePet(w);
            card = w;
        }

        private void PlaceBesidePet(Window w)
        {
            Rect wa = SystemParameters.WorkArea;

            double left = pet.Left - w.ActualWidth - 2;
            if (left < wa.Left + 4) { left = pet.Left + pet.Width + 2; }
            if (left + w.ActualWidth > wa.Right - 4) { left = wa.Right - w.ActualWidth - 4; }

            double top = pet.Top + pet.Height - w.ActualHeight - 34;
            if (top < wa.Top + 4) { top = wa.Top + 4; }

            w.Left = left;
            w.Top = top;
        }

        private void Say(string text, int seconds)
        {
            CloseBubble();
            BubbleWindow b = new BubbleWindow(text);
            b.Show();
            b.UpdateLayout();

            Rect wa = SystemParameters.WorkArea;
            double left = pet.Left + pet.Width / 2 - b.ActualWidth / 2;
            if (left < wa.Left + 4) { left = wa.Left + 4; }
            if (left + b.ActualWidth > wa.Right - 4) { left = wa.Right - b.ActualWidth - 4; }

            double top = pet.Top - b.ActualHeight + 26;
            if (top < wa.Top + 4) { top = pet.Top + 46; }

            b.Left = left;
            b.Top = top;
            bubble = b;

            if (seconds > 0)
            {
                bubbleTimer.Stop();
                bubbleTimer.Interval = TimeSpan.FromSeconds(seconds);
                bubbleTimer.Start();
            }
        }

        private void CloseCard()
        {
            if (card != null)
            {
                card.Close();
                card = null;
            }
            noteBox = null;
        }

        private void CloseBubble()
        {
            if (bubbleTimer != null) { bubbleTimer.Stop(); }
            if (bubble != null)
            {
                bubble.Close();
                bubble = null;
            }
        }

        // ---------- 账本 ----------

        private void OpenLedger()
        {
            if (ledger != null && ledger.IsLoaded)
            {
                ledger.Activate();
                return;
            }
            ledger = new LedgerWindow();
            ledger.Closed += delegate { ledger = null; };
            ledger.Show();
        }

        // ---------- 托盘 ----------

        private void BuildTray()
        {
            tray = new System.Windows.Forms.NotifyIcon();
            tray.Text = "鲸伊吕波 · 鲸账";
            tray.Icon = MakeIcon();
            tray.Visible = true;

            System.Windows.Forms.ContextMenuStrip menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("打开账本", null, delegate { OpenLedger(); });
            menu.Items.Add("让她躲起来 / 出来", null, delegate { TogglePet(); });

            System.Windows.Forms.ToolStripMenuItem fastItem = new System.Windows.Forms.ToolStripMenuItem("演示速度（10×）");
            fastItem.Click += delegate
            {
                fast = !fast;
                fastItem.Checked = fast;
                ScheduleAmbient();
                SchedulePosture();
            };
            menu.Items.Add(fastItem);

            System.Windows.Forms.ToolStripMenuItem sizeMenu =
                new System.Windows.Forms.ToolStripMenuItem("大小");
            sizeItems = new List<System.Windows.Forms.ToolStripMenuItem>();
            double[] opts = { 0.5, 0.75, 1.0, 1.25, 1.5 };
            for (int i = 0; i < opts.Length; i++)
            {
                double v = opts[i];
                System.Windows.Forms.ToolStripMenuItem it =
                    new System.Windows.Forms.ToolStripMenuItem(((int)(v * 100)) + "%");
                it.Tag = v;
                it.Click += delegate { ApplyScale(v); };
                sizeItems.Add(it);
                sizeMenu.DropDownItems.Add(it);
            }
            menu.Items.Add(sizeMenu);

            menu.Items.Add(new System.Windows.Forms.ToolStripSeparator());
            menu.Items.Add("退出", null, delegate { app.Shutdown(); });

            tray.ContextMenuStrip = menu;
            tray.DoubleClick += delegate { OpenLedger(); };

            RefreshSizeChecks();
        }

        private void AnchorPet()
        {
            Rect wa = SystemParameters.WorkArea;
            pet.Left = wa.Right - pet.Width - 28;
            pet.Top = wa.Bottom - pet.Height - 8;
        }

        private void ApplyScale(double s)
        {
            Settings.Set("scale", s.ToString("0.00"));
            pet.ApplyScale(s);
            AnchorPet();
            RefreshSizeChecks();
        }

        private void RefreshSizeChecks()
        {
            if (sizeItems == null || pet == null) { return; }
            for (int i = 0; i < sizeItems.Count; i++)
            {
                object tag = sizeItems[i].Tag;
                sizeItems[i].Checked = tag != null && Math.Abs((double)tag - pet.ScaleValue) < 0.001;
            }
        }

        private static System.Drawing.Icon MakeIcon()
        {
            try
            {
                using (Stream st = PetWindow.OpenPetStream())
                {
                    if (st == null) { return System.Drawing.SystemIcons.Application; }
                    using (System.Drawing.Bitmap src = new System.Drawing.Bitmap(st))
                    using (System.Drawing.Bitmap small = new System.Drawing.Bitmap(src, new System.Drawing.Size(32, 32)))
                    {
                        return System.Drawing.Icon.FromHandle(small.GetHicon());
                    }
                }
            }
            catch
            {
                return System.Drawing.SystemIcons.Application;
            }
        }

        private void TogglePet()
        {
            if (pet.Visibility == Visibility.Visible)
            {
                CloseCard();
                CloseBubble();
                pet.Hide();
            }
            else
            {
                pet.Show();
                pet.Topmost = true;
            }
        }

        // ---------- 工具 ----------

        private static string Clock(int seconds)
        {
            int m = seconds / 60;
            int s = seconds % 60;
            return (m < 10 ? "0" : "") + m + ":" + (s < 10 ? "0" : "") + s;
        }

        public void Dispose()
        {
            if (beat != null) { beat.Stop(); }
            CloseCard();
            CloseBubble();
            if (tray != null)
            {
                tray.Visible = false;
                tray.Dispose();
                tray = null;
            }
        }
    }
}
