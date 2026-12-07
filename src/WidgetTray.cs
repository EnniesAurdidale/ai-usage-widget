using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private enum TrayMode { Folded, Always }
        private enum TrayTextFormat { Full, Compact, Short }

        private const int TrayCallback = 0x800B;
        private const int TrayGraphicSize = 32;
        private static readonly int TaskbarCreated = RegisterWindowMessage("TaskbarCreated");
        // Preserve the notification area placement already associated with the always-visible icon.
        private static readonly Guid TrayIconId = new Guid("061528c9-0cdf-43cd-a082-6df922b8e3ba");
        private TrayMode trayMode;
        private bool foldedToTray, trayRegistered;
        private IntPtr trayOwner;
        private Icon trayImage;
        private string trayPaintKey, trayText;

        private bool ShouldShowTray { get { return trayMode == TrayMode.Always || foldedToTray || clickThrough; } }

        private static string TraySettingsPath
        {
            get { return Path.Combine(Storage.DirectoryPath, "taskbar-mode.json"); }
        }

        private static TrayMode ReadTrayMode()
        {
            try
            {
                if (Json.Serializer().Deserialize<string>(File.ReadAllText(TraySettingsPath, Storage.Utf8)) == "always")
                    return TrayMode.Always;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return TrayMode.Folded;
        }

        private void SetTrayMode(TrayMode requested)
        {
            if (trayMode == requested) return;
            try
            {
                Storage.Write(TraySettingsPath, Json.Serializer().Serialize(requested == TrayMode.Always ? "always" : "folded"));
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                MessageBox.Show(this, "아이콘 표시 방식을 저장하지 못했습니다.", "알림 영역 아이콘",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            trayMode = requested;
            if (!ShouldShowTray) DisposeTray();
            else if (!UpdateTray())
            {
                RestoreTrayControl();
                ShowTrayError();
            }
        }

        private void OpenTaskbarSettings()
        {
            try
            {
                using (Process.Start(new ProcessStartInfo("ms-settings:taskbar") { UseShellExecute = true })) { }
            }
            catch (System.ComponentModel.Win32Exception)
            {
                MessageBox.Show(this, "Windows에서 작업 표시줄 설정을 열지 못했습니다.", "알림 영역 아이콘",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void FoldToTray()
        {
            if (closing) return;
            foldedToTray = true;
            if (!UpdateTray())
            {
                foldedToTray = false;
                ShowTrayError();
                return;
            }
            Hide();
        }

        private void ShowTrayError()
        {
            MessageBox.Show(this, "Windows 알림 영역에 아이콘을 띄우지 못했습니다.", "알림 영역 아이콘",
                MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }

        private void ShowFromTray()
        {
            if (closing) return;
            foldedToTray = false;
            WindowState = FormWindowState.Normal;
            Show();
            if (!clickThrough) Activate();
            if (!ShouldShowTray) DisposeTray();
            if (refreshMinutes > 0) RefreshPublicResets();
            ScheduleMascotAnimation(DateTimeOffset.UtcNow);
            Invalidate();
        }

        private void RefreshTrayVisibility()
        {
            if (closing) return;
            if (!ShouldShowTray)
            {
                if (trayRegistered || trayImage != null) DisposeTray();
                return;
            }
            if (!UpdateTray()) RestoreTrayControl();
        }

        private void RestoreTrayControl()
        {
            if (clickThrough)
            {
                clickThrough = false;
                ApplyOverlay();
            }
            if (foldedToTray) ShowFromTray();
        }

        private void DisposeTray()
        {
            trayCharacterTimer.Stop();
            trayCharacterStep = 0;
            trayCelebrating = false;
            if (trayRegistered)
            {
                var data = NotificationData.For(trayOwner, TrayIconId);
                ShellNotifyIcon(2, ref data);
                trayRegistered = false;
            }
            if (trayImage != null)
            {
                trayImage.Dispose();
                trayImage = null;
            }
            trayText = null;
            trayPaintKey = null;
        }

        private bool UpdateTray()
        {
            if (closing || !ShouldShowTray) return false;
            var now = DateTimeOffset.UtcNow;
            var seconds = now.ToUnixTimeSeconds();
            var summary = BuildTraySummary(seconds);
            var text = TrayTooltip(summary, seconds);
            var size = Math.Max(16, Pixels(16));
            var window = Handle;
            if (trayRegistered && window != trayOwner) DisposeTray();
            var mood = CharacterTray ? CurrentMascotMood(now) : MascotMood.Relaxed;
            var face = mood == MascotMood.Reset ? TrayFace.Ahead : TrayCharacterFrames[trayCharacterStep].Face;
            var key = size + (CharacterTray ? ":character:" + mood + ":" + face : ":bars:" + string.Join("|", summary.Select(m => m.Key())));
            var imageChanged = key != trayPaintKey || trayImage == null;
            var textChanged = text != trayText;
            if (trayRegistered && !imageChanged && !textChanged)
            {
                ScheduleTrayCharacter(now, mood);
                return true;
            }

            var image = imageChanged ? (CharacterTray ? MakeTrayCharacterIcon(size, face, mood) : MakeTrayImage(size, summary)) : trayImage;
            var data = TrayNotification(window, image.Handle, text, imageChanged, textChanged, false);
            if (!trayRegistered || !ShellNotifyIcon(1, ref data))
            {
                data = TrayNotification(window, image.Handle, text, true, true, true);
                trayRegistered = ShellNotifyIcon(0, ref data);
                if (!trayRegistered)
                {
                    trayCharacterTimer.Stop();
                    if (imageChanged) image.Dispose();
                    return false;
                }
                data.Version = 4;
                ShellNotifyIcon(4, ref data);
            }
            if (imageChanged && trayImage != null) trayImage.Dispose();
            trayOwner = window;
            trayImage = image;
            trayPaintKey = key;
            trayText = text;
            ScheduleTrayCharacter(now, mood);
            return true;
        }

        private static NotificationData TrayNotification(IntPtr window, IntPtr icon, string text,
            bool imageChanged, bool textChanged, bool registering)
        {
            var data = NotificationData.For(window, TrayIconId);
            data.Flags |= 128; // Keep the standard tooltip in version 4.
            if (registering) data.Flags |= 1;
            if (imageChanged) data.Flags |= 2;
            if (textChanged) data.Flags |= 4;
            data.Callback = TrayCallback;
            data.Icon = icon;
            data.Tip = text;
            return data;
        }

        private bool HandleTrayMessage(ref Message message)
        {
            if (message.Msg == TaskbarCreated && TaskbarCreated != 0)
            {
                trayRegistered = false;
                RefreshTrayVisibility();
                return false;
            }
            if (message.Msg != TrayCallback) return false;
            if (trayRegistered && !closing)
            {
                var command = message.LParam.ToInt64() & 0xffff;
                if (command == 0x0202 || command == 0x0400 || command == 0x0401)
                    ShowFromTray();
                else if ((command == 0x007b || command == 0x0205) && !menu.Visible)
                {
                    SetForegroundWindow(Handle);
                    menu.Show(Cursor.Position);
                }
            }
            message.Result = IntPtr.Zero;
            return true;
        }

        private TrayMeter[] BuildTraySummary(long now)
        {
            var sharedFromCli = gemini != null && gemini.Rows.Any(IsAntigravityShared);
            var showDesktopShared = PreferDesktopShared(sharedFromCli);
            var hasCliGemini = gemini != null && gemini.Rows.Any(entry => entry != null && !IsAntigravityShared(entry));
            var geminiKey = hasCliGemini ? "Gemini CLI" : "Gemini 데스크톱";
            var keys = new[] { "Codex", "Claude CLI · Pro", "Claude Ultra", geminiKey, Quotas.AntigravitySharedLabel };
            return new[]
            {
                Meter(TrayName("Codex", "Codex"), codex, codexDetail, now),
                Meter(TrayName("Claude CLI · Pro", "Claude Code Pro"), claude, claudeDetail, now),
                Meter(TrayName("Claude Ultra", "Claude Code Ultra"), claudeUltra, ultraDetail, now),
                Meter(TrayName(geminiKey, "Gemini"),
                    hasCliGemini ? gemini : geminiDesktop, hasCliGemini ? geminiDetail : null, now,
                    entry => !IsAntigravityShared(entry)),
                Meter(TrayName(Quotas.AntigravitySharedLabel, "Gemini 외부 모델"), showDesktopShared ? antigravityShared : gemini,
                    showDesktopShared ? null : geminiDetail, now, IsAntigravityShared)
            }.Where((meter, index) => !IsCardHidden(keys[index])).ToArray();
        }

        private TrayMeter Meter(string name, Snapshot snapshot, string detail, long now, Func<QuotaRow, bool> filter = null)
        {
            var periods = (snapshot == null ? Enumerable.Empty<QuotaRow>() : snapshot.Rows)
                .Where(row => row != null && (filter == null || filter(row)))
                .SelectMany(row => new[] { new { Name = "5시간", Window = row.FiveHours },
                    new { Name = "주간", Window = row.Week } })
                .Where(period => period.Window != null && period.Window.Percent.HasValue).ToArray();
            var lowest = periods.Where(period => !period.Window.Reset.HasValue || period.Window.Reset.Value > now)
                .OrderBy(period => period.Window.Percent)
                .ThenBy(period => period.Window.Reset ?? long.MaxValue).FirstOrDefault();
            return new TrayMeter
            {
                Name = name,
                Period = lowest == null ? null : lowest.Name,
                Value = lowest == null ? null : lowest.Window.Percent,
                Reset = lowest == null ? null : lowest.Window.Reset,
                Approximate = lowest != null && lowest.Window.Approximate,
                Expired = lowest == null && periods.Length != 0,
                Historical = IsLastKnown(snapshot, detail, now)
            };
        }

        private static string TrayTooltip(TrayMeter[] summary, long now)
        {
            // The Windows notification-area buffer holds 127 UTF-16 characters plus its terminator.
            const int maxLength = 127;
            const string heading = "최저 잔여 · 초기화까지";
            var text = heading + "\n" + string.Join("\n", summary.Select(m => m.Caption(now, TrayTextFormat.Full)));
            if (text.Length <= maxLength) return text;
            text = string.Join("\n", summary.Select(m => m.Caption(now, TrayTextFormat.Compact)));
            if (text.Length <= maxLength) return text;
            return string.Join("\n", summary.Select(m => m.Caption(now, TrayTextFormat.Short)));
        }

        private bool IsLastKnown(Snapshot snapshot, string detail, long now)
        {
            var staleAfter = (refreshMinutes > 0 ? Math.Max(5, refreshMinutes * 2) : 60) * 60;
            return snapshot != null && (detail != null || snapshot.Source == "history" || now - snapshot.Checked > staleAfter);
        }

        private Icon MakeTrayImage(int size, TrayMeter[] summary)
        {
            if (!summary.Any(meter => meter.Value.HasValue))
                return new Icon(Icon, size, size);

            using (var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb))
            using (var g = Graphics.FromImage(bitmap))
            {
                g.Clear(Color.Transparent);
                DrawTrayGraphic(g, new RectangleF(0, 0, size, size), summary);
                return CopyTrayIcon(bitmap);
            }
        }

        private static Icon CopyTrayIcon(Bitmap bitmap)
        {
            var handle = bitmap.GetHicon();
            try
            {
                using (var draft = Icon.FromHandle(handle)) return (Icon)draft.Clone();
            }
            finally { DestroyIcon(handle); }
        }

        private static void DrawTrayGraphic(Graphics g, RectangleF bounds, TrayMeter[] summary)
        {
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TranslateTransform(bounds.X, bounds.Y);
            g.ScaleTransform(bounds.Width / TrayGraphicSize, bounds.Height / TrayGraphicSize);
            using (var shape = Rounded(new RectangleF(1, 1, 30, 30), 7))
            using (var background = new SolidBrush(Surface))
            using (var frame = new Pen(Color.FromArgb(139, 156, 178), 1.5f))
            {
                g.FillPath(background, shape);
                g.DrawPath(frame, shape);
            }
            var barWidth = Math.Min(4, 24f / summary.Length - 1.5f);
            using (var track = new SolidBrush(Track))
                for (var i = 0; i < summary.Length; i++)
                {
                    var metric = summary[i];
                    var x = TrayBarCenter(i, summary.Length) - barWidth / 2;
                    g.FillRectangle(track, x, 7, barWidth, 18);
                    if (!metric.Value.HasValue) continue;
                    var height = Math.Max(2, metric.Level);
                    using (var fill = new SolidBrush(TrayBarColor(metric)))
                        g.FillRectangle(fill, x, 25 - height, barWidth, height);
                }
            g.Restore(state);
        }

        private static float TrayBarCenter(int index, int count) { return 4 + 24f * (index + .5f) / count; }

        private static Color TrayBarColor(TrayMeter meter)
        {
            return meter.Historical ? Muted : meter.Value == 0 ? Empty : MeterColor(meter.Value.Value);
        }

        private sealed class TrayMeter
        {
            internal string Name, Period;
            internal double? Value;
            internal long? Reset;
            internal bool Historical, Expired, Approximate;

            internal int Level
            {
                get { return Value.HasValue ? (int)Math.Round(Math.Min(100, Math.Max(0, Value.Value)) * .18) : 0; }
            }

            internal string Caption(long now, TrayTextFormat format)
            {
                if (!Value.HasValue) return Name + (Expired ? " 갱신 필요" : " 정보 없음");
                var value = (Historical ? "~" : "") + Value.Value.ToString("0.#", CultureInfo.InvariantCulture) + "%";
                var remaining = Reset.HasValue ? ResetCountdown(Reset.Value - now, format) :
                    format == TrayTextFormat.Full ? "시각 미제공" : "—";
                if (Approximate && Reset.HasValue) remaining = (format == TrayTextFormat.Full ? "약 " : "≈") + remaining;
                if (format == TrayTextFormat.Short) return Name + " " + value + " " + remaining;
                return Name + " " + Period + " " + value + (format == TrayTextFormat.Full ? " · " : " ") + remaining;
            }

            private static string ResetCountdown(long seconds, TrayTextFormat format)
            {
                if (seconds < 60) return format == TrayTextFormat.Full ? "1분 미만" : "<1분";
                var minutes = (seconds + 59) / 60;
                if (format == TrayTextFormat.Short)
                {
                    if (minutes >= 144000) return "99일+";
                    if (minutes >= 1440) return minutes / 1440 + "일";
                    if (minutes >= 60) return minutes / 60 + "시간";
                    return minutes + "분";
                }
                var gap = format == TrayTextFormat.Full ? " " : "";
                var hours = format == TrayTextFormat.Full ? "시간" : "시";
                if (minutes >= 1440)
                {
                    var days = minutes / 1440;
                    return days + "일" + (days >= 10 || minutes % 1440 < 60 ? "" : gap + (minutes % 1440 / 60) + hours);
                }
                if (minutes < 60) return minutes + "분";
                return minutes / 60 + hours + (minutes % 60 == 0 ? "" : gap + (minutes % 60) + "분");
            }

            internal string Key()
            {
                if (!Value.HasValue) return "-";
                return Level + (Historical ? "s" : Value == 0 ? "e" : Value < 20 ? "l" : "n");
            }
        }

        [DllImport("user32.dll")]
        private static extern bool DestroyIcon(IntPtr handle);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int RegisterWindowMessage(string message);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool ShellNotifyIcon(uint message, ref NotificationData icon);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct NotificationData
        {
            internal int Size;
            internal IntPtr Window;
            internal uint Id, Flags, Callback;
            internal IntPtr Icon;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] internal string Tip;
            internal uint State, StateMask;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] internal string Info;
            internal uint Version;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] internal string InfoTitle;
            internal uint InfoFlags;
            internal Guid Guid;
            internal IntPtr BalloonIcon;

            internal static NotificationData For(IntPtr owner, Guid id)
            {
                return new NotificationData
                {
                    Size = Marshal.SizeOf(typeof(NotificationData)), Window = owner, Id = 1,
                    Flags = 32, Guid = id, Tip = "", Info = "", InfoTitle = ""
                };
            }
        }
    }
}
