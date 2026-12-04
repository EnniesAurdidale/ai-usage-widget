using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private bool ConnectService(IWin32Window owner, CustomSubscription original = null)
        {
            using (var dialog = new ServiceLoginWindow(this, original))
                return dialog.ShowDialog(owner) == DialogResult.OK;
        }

        private static Dictionary<string, QuotaResult> QueryExistingService(string service, CancellationToken token)
        {
            var results = new Dictionary<string, QuotaResult>();
            var current = LiveBindings.Load();
            if (service == ServiceAccounts.CodexAccount)
            {
                results["codex"] = Codex.Query(token);
                if (results["codex"].Snapshot != null && results["codex"].Snapshot.Source != "live")
                    results["codex"].Snapshot = null;
            }
            else if (service == ServiceAccounts.ClaudeAccount)
            {
                var cache = new ClaudeUsageCache();
                var profile = ClaudeProfile.Selected;
                cache.Read(profile);
                if (!string.IsNullOrEmpty(profile))
                    results[ClaudeLive.CacheKey(profile, false)] = ClaudeLive.Query(profile, cache.Account,
                        current.UltraAccount, false, token);
                if (!string.IsNullOrEmpty(current.UltraAccount) && !token.IsCancellationRequested)
                    results["claude-ultra-live"] = ClaudeLive.Query(profile, cache.Account, current.UltraAccount, true, token);
            }
            else
                results["gemini-live"] = new AntigravityLive().Query(current, token);
            return results;
        }

        private void ApplyExistingService(Dictionary<string, QuotaResult> results)
        {
            foreach (var item in results.Where(entry => entry.Value.Snapshot != null))
            {
                Storage.Save(item.Key, item.Value.Snapshot, false);
                if (item.Key == "codex") codexDetail = null;
                else if (item.Key == "gemini-live") geminiDetail = null;
                else if (item.Key == "claude-ultra-live") ultraDetail = null;
                else claudeDetail = null;
            }
            LoadSnapshots();
            RebuildRows();
        }

        private sealed class ServiceLoginWindow : Form
        {
            private readonly Widget widget;
            private readonly CustomSubscription original;
            private readonly CancellationTokenSource stopped = new CancellationTokenSource();
            private readonly ComboBox providers;
            private readonly TextBox nickname;
            private readonly Label nameLabel, instructions, status;
            private readonly Button login, check;
            private bool verifying;
            private bool waitingForAntigravity;

            internal ServiceLoginWindow(Widget widget, CustomSubscription original)
            {
                this.widget = widget;
                this.original = original;
                Text = original == null ? "서비스 연결" : "계정 다시 로그인";
                ClientSize = new Size(482, 275);
                BackColor = Surface;
                ForeColor = Foreground;
                Font = WidgetFonts.Dialog;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterParent;
                ShowInTaskbar = false;
                MaximizeBox = MinimizeBox = false;
                AutoScaleDimensions = new SizeF(96, 96);
                AutoScaleMode = AutoScaleMode.Dpi;

                LabelAt("서비스", 18, 26, 100, 21);
                providers = new ComboBox { AccessibleName = "서비스", DropDownStyle = ComboBoxStyle.DropDownList };
                providers.Items.AddRange(ServiceAccounts.Names);
                providers.SetBounds(135, 22, 327, 24);
                Controls.Add(providers);
                nameLabel = LabelAt("표시 이름 (선택)", 18, 62, 112, 21);
                nickname = new TextBox { AccessibleName = "표시 이름", MaxLength = 64, BackColor = Card,
                    ForeColor = Foreground, BorderStyle = BorderStyle.FixedSingle, Text = original == null ? "" : original.Name };
                nickname.SetBounds(135, 58, 327, 24);
                Controls.Add(nickname);
                instructions = LabelAt("", 18, 99, 444, 55);
                instructions.ForeColor = SupportingText;
                status = LabelAt("", 18, 161, 444, 55);
                login = ButtonAt("로그인", 350, 227, 112);
                login.BackColor = Color.FromArgb(35, 65, 65);
                login.Click += (_, __) => BeginLogin();
                check = ButtonAt("기존 로그인 사용", 184, 227, 154);
                check.Click += async (_, __) => await ConfirmCurrent(Service);
                var cancel = ButtonAt("닫기", 18, 227, 83);
                cancel.DialogResult = DialogResult.Cancel;
                CancelButton = cancel;
                AcceptButton = login;
                providers.SelectedIndexChanged += (_, __) => UpdateProvider();
                providers.SelectedIndex = original == null ? 0 : Array.IndexOf(ServiceAccounts.Providers, original.Source);
                providers.Enabled = original == null;
                FormClosed += (_, __) => stopped.Cancel();
            }

            private string Service { get { return ServiceAccounts.Providers[providers.SelectedIndex]; } }

            private void UpdateProvider()
            {
                var separate = ServiceAccounts.IsSeparateAccount(Service);
                nameLabel.Visible = nickname.Visible = separate;
                check.Visible = original == null;
                check.Text = "기존 로그인 사용";
                instructions.Text = separate ?
                    "로그인을 누르면 서비스의 공식 로그인 창이 열립니다. 로그인 후 위젯이 사용량을 확인합니다." :
                    "Antigravity는 Google에서 활성화한 계정의 사용량을 표시합니다. 공식 로그인에서 사용할 계정을 선택해 주세요.";
                status.Text = "";
            }

            private async void BeginLogin()
            {
                var service = Service;
                var token = stopped.Token;
                var id = original == null ? Guid.NewGuid().ToString("N") : original.Id;
                var title = nickname.Text.Trim();
                if (title.Length == 0)
                {
                    var number = 2;
                    do { title = ServiceAccounts.Name(service) + " · 계정 " + number++; }
                    while (widget.subscriptions.Any(entry => entry.Name == title));
                }
                SetBusy(true);
                try
                {
                    var plan = ServiceAccounts.Login(service, id);
                    if (plan == null) { ShowStatus(ServiceAccounts.Name(service) + " CLI 설치가 필요합니다.", true); return; }
                    using (var process = Process.Start(plan))
                    {
                        if (process == null) { ShowStatus("공식 로그인 창을 시작하지 못했습니다.", true); return; }
                        if (service == ServiceAccounts.AntigravityAccount)
                        {
                            waitingForAntigravity = true;
                            check.Text = "로그인 완료 확인";
                            check.Enabled = true;
                            if (widget.gemini == null)
                                ShowStatus("Antigravity 로그인 완료를 기다리고 있습니다. 로그인한 계정의 사용량을 자동으로 확인합니다.", false);
                            else
                                ShowStatus("다른 Google 계정으로 바꾸셨다면 로그인 완료 확인을 누르거나 Antigravity 터미널을 닫으세요.", false);
                        }
                        else ShowStatus("열린 창에서 로그인해 주세요. 완료되면 사용량을 조회합니다.", false);
                        var loginFinished = Task.Run(() => WaitForLogin(process, token));
                        if (waitingForAntigravity && widget.gemini == null)
                            await WaitForAntigravity(loginFinished, token);
                        var exit = await loginFinished;
                        if (token.IsCancellationRequested || IsDisposed) return;
                        if (service == ServiceAccounts.AntigravityAccount)
                        {
                            waitingForAntigravity = false;
                            await ConfirmCurrent(service);
                            return;
                        }
                        if (exit != 0) { ShowStatus("로그인이 완료되지 않았습니다. 공식 로그인 창의 안내를 확인해 주세요.", true); return; }
                    }
                    ShowStatus("로그인 완료. 사용량을 조회하고 있습니다.", false);
                    var account = ServiceAccounts.Create(service, id, title);
                    var result = await Task.Run(() => account.Query(token));
                    if (token.IsCancellationRequested || IsDisposed) return;
                    account.LastSnapshot = result.Snapshot;
                    if (widget.UpsertSubscription(this, original, account, result.Status)) DialogResult = DialogResult.OK;
                }
                catch (IOException) { ShowStatus("로그인 프로필을 만들 수 없습니다.", true); }
                catch (UnauthorizedAccessException) { ShowStatus("로그인 프로필에 접근할 수 없습니다.", true); }
                catch (Win32Exception) { ShowStatus("공식 로그인 창을 시작하지 못했습니다.", true); }
                catch (InvalidOperationException) { ShowStatus("로그인 프로세스에 연결하지 못했습니다.", true); }
                finally
                {
                    waitingForAntigravity = false;
                    if (!IsDisposed && !verifying) SetBusy(false);
                }
            }

            private async Task WaitForAntigravity(Task<int> loginFinished, CancellationToken token)
            {
                while (!loginFinished.IsCompleted && !token.IsCancellationRequested)
                {
                    await Task.WhenAny(loginFinished, Task.Delay(8000, token));
                    if (!loginFinished.IsCompleted && !token.IsCancellationRequested)
                        await ConfirmCurrent(ServiceAccounts.AntigravityAccount, true);
                }
            }

            private async Task ConfirmCurrent(string service, bool quiet = false)
            {
                if (verifying) return;
                verifying = true;
                SetBusy(true);
                if (!quiet) ShowStatus("로그인한 계정의 사용량을 확인하고 있습니다.", false);
                var token = stopped.Token;
                try
                {
                    var results = await Task.Run(() => QueryExistingService(service, token));
                    if (token.IsCancellationRequested || IsDisposed) return;
                    if (results.Values.Any(result => result.Snapshot != null))
                    {
                        widget.ApplyExistingService(results);
                        DialogResult = DialogResult.OK;
                    }
                    else if (!quiet)
                    {
                        var detail = results.Values.Select(result => result.Status).FirstOrDefault(value => value != null);
                        ShowStatus(detail ?? "연결된 구독의 한도를 찾지 못했습니다. 로그인 상태를 확인해 주세요.", true);
                    }
                }
                catch (IOException) { ShowStatus("계정 조회 결과를 저장하지 못했습니다.", true); }
                catch (UnauthorizedAccessException) { ShowStatus("계정 조회 결과를 저장할 수 없습니다.", true); }
                finally
                {
                    verifying = false;
                    if (!IsDisposed) SetBusy(false);
                }
            }

            private static int WaitForLogin(Process process, CancellationToken token)
            {
                while (!token.IsCancellationRequested)
                    if (process.WaitForExit(250)) return process.ExitCode;
                return -1;
            }

            private void SetBusy(bool busy)
            {
                providers.Enabled = original == null && !busy && !waitingForAntigravity;
                nickname.Enabled = !busy && !waitingForAntigravity;
                login.Enabled = !busy && !waitingForAntigravity;
                check.Enabled = !busy || waitingForAntigravity && !verifying;
            }

            private void ShowStatus(string text, bool error)
            {
                if (IsDisposed) return;
                status.Text = text;
                status.ForeColor = error ? Low : Accent;
            }

            private Label LabelAt(string text, int x, int y, int width, int height)
            {
                var label = new Label { Text = text, Bounds = new Rectangle(x, y, width, height) };
                Controls.Add(label);
                return label;
            }

            private Button ButtonAt(string text, int x, int y, int width)
            {
                var button = new Button { Text = text, BackColor = Card, ForeColor = Foreground, FlatStyle = FlatStyle.Flat };
                button.FlatAppearance.BorderColor = Border;
                button.SetBounds(x, y, width, 31);
                Controls.Add(button);
                return button;
            }
        }
    }
}
