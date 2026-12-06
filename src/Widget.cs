using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageWidget
{
    internal sealed partial class Widget : Form
    {
        private const int DefaultRefreshMinutes = 5;
        private static readonly int[] RefreshIntervals = { 1, 3, 5, 10, 15, 0 };
        private static readonly CultureInfo Korean = CultureInfo.GetCultureInfo("ko-KR");
        private readonly CancellationTokenSource lifetime = new CancellationTokenSource();
        private readonly System.Windows.Forms.Timer repaint = new System.Windows.Forms.Timer { Interval = 15000 };
        private readonly System.Windows.Forms.Timer polling = new System.Windows.Forms.Timer();
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ToolTip tip = new ToolTip();
        private readonly ClaudeUsageCache claudeUsage = new ClaudeUsageCache();
        private readonly AntigravityLive antigravityLive = new AntigravityLive();
        private readonly HeaderAction refreshButton = new HeaderAction(HeaderGlyph.Refresh, "새로고침");
        private readonly HeaderAction resetsButton = new HeaderAction(HeaderGlyph.Resets, "글로벌 리셋 트래커");
        private readonly HeaderAction settingsButton = new HeaderAction(HeaderGlyph.Settings, "설정");
        private readonly HeaderAction foldButton = new HeaderAction(HeaderGlyph.Fold, "알림 영역에 접기");
        private readonly HeaderAction closeButton = new HeaderAction(HeaderGlyph.Close, "닫기");
        private readonly Panel gaugeOptions = new Panel();
        private readonly GaugeOption ringOption = new GaugeOption(GaugeMode.Ring, "원형");
        private readonly GaugeOption barOption = new GaugeOption(GaugeMode.Bar, "막대");
        private List<DisplayRow> rows = new List<DisplayRow>();
        private List<HoverTarget> targets = new List<HoverTarget>();
        private Snapshot codex, claude, gemini, claudeUltra, geminiDesktop, antigravityShared;
        private LiveBindings bindings;
        private bool claudeConnected, geminiConnected, querying, closing, waitingForDesktop;
        private readonly bool startFolded;
        private int refreshMinutes;
        private GaugeMode gaugeMode;
        private string codexDetail, claudeDetail, ultraDetail, geminiDetail;

        internal Widget(Icon icon, bool startFolded = false)
        {
            this.startFolded = startFolded;
            Text = Program.AppName;
            Icon = icon;
            BackColor = Surface;
            FormBorderStyle = FormBorderStyle.None;
            AutoScaleMode = AutoScaleMode.None;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            KeyPreview = true;
            using (var g = CreateGraphics()) dpiScale = Math.Max(1, g.DpiX / 96f);
            scale = dpiScale * UiScaleMultiplier;
            refreshMinutes = ReadRefreshMinutes();
            gaugeMode = ReadGaugeMode();
            trayMode = ReadTrayMode();
            overlay = ReadOverlay();
            ApplyOverlay();
            ContextMenuStrip = menu;
            menu.Renderer = new WidgetMenuRenderer();
            menu.Font = WidgetFonts.Dialog;
            menu.ForeColor = Foreground;
            menu.BackColor = Card;
            menu.Opening += (_, __) => BuildMenu();
            tip.InitialDelay = 350;
            tip.AutoPopDelay = 12000;
            tip.ShowAlways = true;
            gaugeOptions.TabIndex = 0;
            gaugeOptions.TabStop = false;
            gaugeOptions.BackColor = Surface;
            gaugeOptions.Paint += PaintGaugeRail;
            ringOption.TabIndex = 0;
            barOption.TabIndex = 1;
            refreshButton.TabIndex = 1;
            resetsButton.TabIndex = 2;
            settingsButton.TabIndex = 3;
            foldButton.TabIndex = 4;
            closeButton.TabIndex = 5;
            gaugeOptions.Controls.AddRange(new Control[] { ringOption, barOption });
            SyncGaugeOptions();
            ringOption.CheckedChanged += (_, __) => { if (ringOption.Checked) SetGaugeMode(GaugeMode.Ring); };
            barOption.CheckedChanged += (_, __) => { if (barOption.Checked) SetGaugeMode(GaugeMode.Bar); };
            tip.SetToolTip(ringOption, "원형 게이지로 표시");
            tip.SetToolTip(barOption, "막대 게이지로 표시");
            SetRefreshState(false);
            tip.SetToolTip(resetsButton, "글로벌 리셋과 초기화권 공지 보기");
            tip.SetToolTip(settingsButton, "설정");
            tip.SetToolTip(foldButton, "알림 영역에 접기");
            tip.SetToolTip(closeButton, "위젯 닫기");
            refreshButton.Click += (_, __) => RefreshWidget();
            resetsButton.Click += (_, __) => ShowResetTracker();
            settingsButton.Click += (_, __) => ShowOptions(OptionsPage.Display);
            foldButton.Click += (_, __) => FoldToTray();
            closeButton.Click += (_, __) => Close();
            Controls.AddRange(new Control[] { gaugeOptions, refreshButton, resetsButton, settingsButton, foldButton, closeButton });
            trayCharacterTimer.Tick += (_, __) => AdvanceTrayCharacter();
            ApplySkin();
            ReadSubscriptions();
            LoadSnapshots();
            ReadConnections();
            LoadPublicResetCaches();
            RebuildRows();
            RestorePosition();
            mascotTimer.Tick += (_, __) => UpdateMascotAnimation();
            repaint.Tick += (_, __) =>
            {
                var visible = Visible && WindowState != FormWindowState.Minimized;
                if ((visible && SdSkin) || (CharacterTray && ShouldShowTray)) UpdateMascotUsage(DateTimeOffset.UtcNow);
                if (visible)
                {
                    if (refreshMinutes > 0) RefreshPublicResets();
                    Invalidate();
                }
                if (resetTracker != null) resetTracker.Tick();
                RefreshTrayVisibility();
            };
            polling.Tick += (_, __) => RefreshUsage();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            repaint.Start();
            ScheduleRefresh();
            if (startFolded) FoldToTray();
            else
            {
                UpdateTray();
                if (refreshMinutes > 0) RefreshPublicResets();
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            closing = true;
            polling.Stop();
            repaint.Stop();
            lifetime.Cancel();
            if (!querying) lifetime.Dispose();
            SavePosition();
            polling.Dispose();
            repaint.Dispose();
            mascotTimer.Dispose();
            tip.Dispose();
            DisposeTray();
            trayCharacterTimer.Dispose();
            menu.Dispose();
            DisposeFonts();
            base.OnFormClosed(e);
        }

        private void BuildMenu()
        {
            while (menu.Items.Count != 0)
            {
                var item = menu.Items[0];
                menu.Items.RemoveAt(0);
                item.Dispose();
            }
            if ((!Visible || WindowState == FormWindowState.Minimized) && trayRegistered)
                menu.Items.Add("위젯 열기").Click += (_, __) => ShowFromTray();
            var refresh = menu.Items.Add("새로고침");
            refresh.Enabled = !querying;
            refresh.Click += (_, __) => RefreshWidget();
            menu.Items.Add("글로벌 리셋 트래커").Click += (_, __) => ShowResetTracker();
            var passthrough = new ToolStripMenuItem("클릭 통과") { Checked = clickThrough, Enabled = overlay };
            passthrough.Click += (_, __) => SetClickThrough(!clickThrough);
            menu.Items.Add(passthrough);
            menu.Items.Add("설정 열기").Click += (_, __) => ShowOptions(OptionsPage.Display);
            var connections = new ToolStripMenuItem("계정 및 연결");
            connections.DropDown.Font = menu.Font;
            connections.DropDownItems.Add("구독 관리").Click += (_, __) => ShowOptions(OptionsPage.Accounts);
            connections.DropDownItems.Add(new ToolStripSeparator());
            AddBuiltInConnections(connections.DropDownItems);
            menu.Items.Add(connections);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("종료").Click += (_, __) => Close();
        }

        private void AddBuiltInConnections(ToolStripItemCollection items)
        {
            items.Add("Claude CLI 프로필 선택").Click += (_, __) => ChooseClaudeProfile();
            AddConnection(items, "Claude 상태줄", "claude", claudeConnected);
            AddConnection(items, "Antigravity 상태줄", "gemini", geminiConnected);
            var desktop = items.Add("Antigravity 데스크톱 한도 받기");
            desktop.Enabled = !querying;
            desktop.Click += (_, __) => RefreshUsage(true);
        }

        private void AddConnection(ToolStripItemCollection items, string name, string provider, bool connected)
        {
            var entry = items.Add(name + (connected ? " 연결 해제" : " 연결"));
            entry.Click += (_, __) =>
            {
                try
                {
                    Bridge.Configure(provider, !connected);
                    ReadConnections();
                    RebuildRows();
                    MessageBox.Show(this, connected
                        ? "상태줄 설정을 되돌렸습니다. 해당 CLI를 다시 열면 반영됩니다."
                        : provider == "claude"
                        ? "Claude Code를 다시 열고 /usage를 실행하면 한도를 받아옵니다. 평소 세션에서 받은 한도도 표시합니다."
                        : "로그인된 Antigravity CLI를 다시 열고 /usage를 실행하면 한도를 받아옵니다.",
                        Program.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, ex.Message, "상태줄 연결", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            };
        }

        private void ReadConnections()
        {
            claudeConnected = Bridge.Connected("claude");
            geminiConnected = Bridge.Connected("gemini");
        }

        private void ChooseClaudeProfile()
        {
            using (var dialog = new FolderBrowserDialog())
            {
                dialog.Description = "Claude Code에서 사용하는 설정 폴더를 선택해 주세요.";
                dialog.ShowNewFolderButton = false;
                dialog.SelectedPath = ClaudeProfile.Selected ??
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                try
                {
                    ClaudeProfile.Select(dialog.SelectedPath);
                    ReadConnections();
                    LoadSnapshots();
                    RebuildRows();
                }
                catch (IOException ex)
                {
                    MessageBox.Show(this, ex.Message, "Claude CLI 프로필", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                catch (UnauthorizedAccessException ex)
                {
                    MessageBox.Show(this, ex.Message, "Claude CLI 프로필", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
        }

        private void RefreshWidget()
        {
            RefreshPublicResets();
            RefreshUsage();
        }

        private async void RefreshUsage(bool waitForDesktop = false)
        {
            if (closing || querying) return;
            querying = true;
            waitingForDesktop = waitForDesktop;
            polling.Stop();
            SetRefreshState(true);
            var token = lifetime.Token;
            try
            {
                ReadConnections();
                LoadSnapshots();
                RebuildRows();
                if (waitForDesktop || string.IsNullOrEmpty(bindings.UltraAccount))
                {
                    var panels = await Task.Run(() => OpenPanels.Query(token, waitForDesktop));
                    if (closing) return;
                    waitingForDesktop = false;
                    if (panels != null)
                    {
                        Storage.Save("claude-ultra", panels.ClaudeUltra, true);
                        Storage.Save("gemini-desktop", panels.GeminiDesktop, true);
                        Storage.Save("antigravity-shared", panels.AntigravityShared, true);
                        LoadSnapshots();
                        RebuildRows();
                    }
                }
                await RefreshSubscriptions(token);
                if (closing) return;
                var profile = ClaudeProfile.Selected;
                var proAccount = claudeUsage.Account;
                var settings = bindings;
                var response = await Task.Run(() => Codex.Query(token));
                if (closing) return;
                codexDetail = response.Status;
                if (response.Snapshot != null && (codex == null || response.Snapshot.Checked >= codex.Checked))
                {
                    codex = response.Snapshot;
                    Storage.Save("codex", codex, false);
                }
                var pro = await Task.Run(() => ClaudeLive.Query(profile, proAccount, settings.UltraAccount, false, token));
                if (closing) return;
                claudeDetail = pro.Status;
                Storage.Save(ClaudeLive.CacheKey(profile, false), pro.Snapshot, false);
                var ultra = await Task.Run(() => ClaudeLive.Query(profile, proAccount, settings.UltraAccount, true, token));
                if (closing) return;
                ultraDetail = ultra.Status;
                Storage.Save(ClaudeLive.CacheKey(profile, true), ultra.Snapshot, false);
                LoadSnapshots();
                RebuildRows();
                var agy = await Task.Run(() => antigravityLive.Query(settings, token));
                if (closing) return;
                geminiDetail = agy.Status;
                Storage.Save("gemini-live", agy.Snapshot, false);
                LoadSnapshots();
            }
            catch (Exception ex)
            {
                if (closing) return;
                codexDetail = ex.Message;
            }
            finally
            {
                querying = false;
                waitingForDesktop = false;
                if (closing) lifetime.Dispose();
                else
                {
                    SetRefreshState(false);
                    ScheduleRefresh();
                    RebuildRows();
                    if (subscriptionsNeedRefresh)
                    {
                        subscriptionsNeedRefresh = false;
                        BeginInvoke((Action)(() => RefreshUsage()));
                    }
                }
            }
        }

        private void SetRefreshState(bool busy)
        {
            refreshButton.Busy = busy;
            refreshButton.AccessibleName = busy ? "갱신 중" : "새로고침";
            refreshButton.Cursor = busy ? Cursors.AppStarting : Cursors.Hand;
            tip.SetToolTip(refreshButton, busy ? "갱신 중" : "지금 새로고침 (F5)");
            refreshButton.Invalidate();
        }

        private void ScheduleRefresh()
        {
            polling.Stop();
            if (closing || querying || refreshMinutes == 0) return;
            polling.Interval = refreshMinutes * 60000;
            polling.Start();
        }

        private static string RefreshSettingsPath
        {
            get { return Path.Combine(Storage.DirectoryPath, "refresh-minutes.json"); }
        }

        private static int ReadRefreshMinutes()
        {
            try
            {
                int minutes;
                if (int.TryParse(File.ReadAllText(RefreshSettingsPath, Storage.Utf8), out minutes) &&
                    RefreshIntervals.Contains(minutes)) return minutes;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return DefaultRefreshMinutes;
        }

        private void SetRefreshMinutes(int minutes)
        {
            try
            {
                Storage.Write(RefreshSettingsPath, minutes.ToString(CultureInfo.InvariantCulture));
                refreshMinutes = minutes;
                ScheduleRefresh();
                Invalidate();
            }
            catch (IOException ex)
            {
                MessageBox.Show(this, ex.Message, "자동 갱신 설정", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            catch (UnauthorizedAccessException ex)
            {
                MessageBox.Show(this, ex.Message, "자동 갱신 설정", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private static string GaugeSettingsPath
        {
            get { return Path.Combine(Storage.DirectoryPath, "gauge-mode.json"); }
        }

        private static GaugeMode ReadGaugeMode()
        {
            try
            {
                var value = Json.Serializer().Deserialize<string>(File.ReadAllText(GaugeSettingsPath, Storage.Utf8));
                if (value == "bar") return GaugeMode.Bar;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            return GaugeMode.Ring;
        }

        private void SetGaugeMode(GaugeMode requested)
        {
            if (gaugeMode == requested) return;
            try
            {
                Storage.Write(GaugeSettingsPath, Json.Serializer().Serialize(requested == GaugeMode.Bar ? "bar" : "ring"));
                gaugeMode = requested;
                SyncGaugeOptions();
                Invalidate();
            }
            catch (Exception error)
            {
                if (!(error is IOException || error is UnauthorizedAccessException)) throw;
                SyncGaugeOptions();
                MessageBox.Show(this, "보기 설정을 저장하지 못했습니다.", "게이지 표시", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void SyncGaugeOptions()
        {
            ringOption.Checked = gaugeMode == GaugeMode.Ring;
            barOption.Checked = gaugeMode == GaugeMode.Bar;
        }

        private void LoadSnapshots()
        {
            bindings = LiveBindings.Load();
            codex = Storage.Load("codex") ?? codex;
            var profile = ClaudeProfile.Selected;
            var status = Storage.Load(ClaudeProfile.SnapshotKey(profile));
            var usage = claudeUsage.Read(profile);
            var pro = Storage.Load(ClaudeLive.CacheKey(profile, false));
            claude = Newer(usage, Newer(MatchingAccount(status, claudeUsage.Account),
                MatchingAccount(pro, claudeUsage.Account)));
            gemini = Newer(Storage.Load("gemini-live"), Storage.Load("gemini")) ?? gemini;
            claudeUltra = string.IsNullOrEmpty(bindings.UltraAccount) ? Storage.Load("claude-ultra") :
                MatchingAccount(Storage.Load(ClaudeLive.CacheKey(profile, true)), bindings.UltraAccount);
            geminiDesktop = Storage.Load("gemini-desktop") ?? geminiDesktop;
            antigravityShared = Storage.Load("antigravity-shared") ?? antigravityShared;
        }

        private static Snapshot Newer(Snapshot first, Snapshot second)
        {
            return first != null && (second == null || first.Checked >= second.Checked) ? first : second;
        }

        private static Snapshot MatchingAccount(Snapshot value, string account)
        {
            return value != null && account != null && value.Account == account ? value : null;
        }

        private static bool IsAntigravityShared(QuotaRow entry)
        {
            return entry != null && entry.Label == Quotas.AntigravitySharedLabel;
        }

        private bool PreferDesktopShared(bool sharedFromCli)
        {
            return antigravityShared != null && (!sharedFromCli || antigravityShared.Checked > gemini.Checked);
        }

        private void RebuildRows()
        {
            var list = new List<DisplayRow>();
            var sharedFromCli = gemini != null && gemini.Rows.Any(IsAntigravityShared);
            var showDesktopShared = PreferDesktopShared(sharedFromCli);
            AddRows(list, codex, "Codex", querying ? "조회 중" :
                codexDetail == null ? "조회 대기" : "조회 실패", codexDetail);
            AddRows(list, gemini, "Gemini CLI", geminiDetail != null ? "조회 확인 필요" : "갱신 대기", geminiDetail,
                showDesktopShared ? Quotas.AntigravitySharedLabel : null);
            AddRows(list, claude, "Claude CLI · Pro", claudeDetail != null ? "조회 확인 필요" : "갱신 대기", claudeDetail);
            AddRows(list, claudeUltra, "Claude Ultra", ultraDetail != null ? "조회 확인 필요" : "갱신 대기", ultraDetail);
            if (waitingForDesktop || geminiDesktop != null)
                AddRows(list, waitingForDesktop ? null : geminiDesktop, "Gemini 데스크톱",
                    waitingForDesktop ? "View Usage 열기" : "한도 화면 대기",
                    "Antigravity의 모델 선택 메뉴에서 View Usage를 열어 주세요.");
            if (showDesktopShared || !sharedFromCli)
                AddRows(list, waitingForDesktop ? null : antigravityShared, Quotas.AntigravitySharedLabel,
                    waitingForDesktop ? "View Usage 열기" : "갱신 대기",
                    waitingForDesktop || antigravityShared == null ?
                        "Antigravity의 Claude·GPT 공용 한도입니다. 앱의 View Usage 화면에서도 읽을 수 있습니다." : null);
            AddSubscriptionRows(list);
            rows = ApplyCardLayout(list);
            UpdateMascotUsage(DateTimeOffset.UtcNow);
            if (WindowState != FormWindowState.Minimized)
            {
                var previousSize = ClientSize;
                LayoutSurface();
                if (Visible && previousSize != ClientSize)
                    Location = InWorkArea(Location, Screen.FromControl(this).WorkingArea);
                Invalidate();
            }
            UpdateTray();
        }

        private static void AddRows(List<DisplayRow> list, Snapshot snapshot, string label, string empty, string detail,
            string hiddenLabel = null)
        {
            var quotaRows = snapshot == null ? null : snapshot.Rows.Where(row =>
                row != null && (hiddenLabel == null || row.Label != hiddenLabel)).ToList();
            if (quotaRows == null || quotaRows.Count == 0)
            {
                list.Add(new DisplayRow { Row = new QuotaRow { Label = label }, Status = empty, Detail = detail, MeterSource = label });
                return;
            }
            foreach (var row in quotaRows)
            {
                var time = DateTimeOffset.FromUnixTimeSeconds(snapshot.Checked).ToLocalTime();
                list.Add(new DisplayRow { Row = row, Snapshot = snapshot,
                    Status = time.ToString(time.Date == DateTime.Today ? "HH:mm" : "M'/'d", Korean),
                    Detail = detail, MeterSource = label });
            }
        }

        private static string PositionPath { get { return Path.Combine(Storage.DirectoryPath, "position.json"); } }

        private void RestorePosition()
        {
            var bounds = Screen.PrimaryScreen.WorkingArea;
            var position = new Point(bounds.Right - Width - 16, bounds.Top + 20);
            try
            {
                var saved = Json.Serializer().Deserialize<int[]>(File.ReadAllText(PositionPath, Storage.Utf8));
                if (saved != null && (saved.Length == 2 || saved.Length == 4))
                {
                    var candidate = new Point(saved[0], saved[1]);
                    var monitor = Screen.FromPoint(candidate).WorkingArea;
                    if (saved.Length == 4 && saved[2] >= MinimumWidth && saved[3] >= MinimumHeight)
                        ClientSize = FitSize(saved[2], saved[3], monitor);
                    var area = new Rectangle(candidate, Size);
                    if (Screen.AllScreens.Any(screen => screen.WorkingArea.IntersectsWith(area)))
                        position = InWorkArea(candidate, Screen.FromRectangle(area).WorkingArea);
                    else
                        position = InWorkArea(new Point(bounds.Right - Width - 16, bounds.Top + 20), bounds);
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (ArgumentException) { }
            catch (InvalidOperationException) { }
            Location = position;
        }

        private void SavePosition()
        {
            var normal = WindowState == FormWindowState.Normal;
            var bounds = normal ? Bounds : RestoreBounds;
            if (bounds.Width <= 0 || bounds.Height <= 0) return;
            var width = normal ? SurfaceWidth : (int)Math.Round(bounds.Width / scale);
            var height = normal ? SurfaceHeight : (int)Math.Round(bounds.Height / scale);
            try { Storage.Write(PositionPath, Json.Serializer().Serialize(new[] { bounds.Left, bounds.Top, width, height })); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        private sealed class DisplayRow
        {
            internal QuotaRow Row;
            internal Snapshot Snapshot;
            internal string Status;
            internal string Detail;
            internal string DisplayName, FirstCaption, SecondCaption;
            internal string Key, DefaultName;
            internal string MeterSource;
            internal bool Custom;
        }

        private sealed class HoverTarget
        {
            internal readonly RectangleF Area;
            internal readonly string Text;
            internal readonly Uri Link;
            internal HoverTarget(RectangleF area, string text, Uri link = null) { Area = area; Text = text; Link = link; }
        }

    }
}
