using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private bool EditWebAccount(IWin32Window owner, CustomSubscription original)
        {
            using (var editor = new WebDashboardEditor(original))
                return editor.ShowDialog(owner) == DialogResult.OK &&
                    UpsertSubscription(owner, original, editor.Subscription, null);
        }

        private sealed class WebDashboardEditor : Form
        {
            private readonly WebView2 browser = new WebView2 { Dock = DockStyle.Fill };
            private readonly TextBox title, address;
            private readonly Label location, status;
            private readonly Button open, markPage, save;
            private readonly Slot first, second;
            private readonly string profile;
            private CoreWebView2Environment environment;
            private Uri dashboard;
            private Slot picking;
            private string requestId;
            private bool pickingReset, busy;

            internal CustomSubscription Subscription { get; private set; }

            internal WebDashboardEditor(CustomSubscription original)
            {
                profile = original == null ? Guid.NewGuid().ToString("N") : original.Id;
                Text = "웹 서비스 연결";
                ClientSize = new Size(1000, 710);
                MinimumSize = new Size(770, 540);
                StartPosition = FormStartPosition.CenterScreen;
                BackColor = Surface;
                ForeColor = Foreground;
                Font = WidgetFonts.Dialog;
                AutoScaleDimensions = new SizeF(96, 96);
                AutoScaleMode = AutoScaleMode.Dpi;

                var header = new Panel { Dock = DockStyle.Top, Height = 92, BackColor = Card };
                var footer = new Panel { Dock = DockStyle.Bottom, Height = 148, BackColor = Card };
                Controls.Add(browser);
                Controls.Add(footer);
                Controls.Add(header);

                LabelAt(header, "서비스 이름", 15, 14, 105);
                title = Entry(header, "서비스 이름", 122, 10, 196, original == null ? "" : original.Name);
                title.MaxLength = 64;
                LabelAt(header, "사용량 페이지", 15, 45, 105);
                address = Entry(header, "사용량 페이지 주소", 122, 41, 602, original == null ? "" : original.Location);
                address.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                open = ButtonAt(header, "페이지 열기", 735, 38, 108);
                open.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                open.Click += (_, __) => OpenPage();
                markPage = ButtonAt(header, "현재 페이지 지정", 851, 38, 134);
                markPage.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                markPage.Click += (_, __) => UseCurrentPage();
                markPage.Enabled = false;
                location = LabelAt(header, "", 15, 70, 970);
                location.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                location.AutoEllipsis = true;
                location.ForeColor = SupportingText;

                LabelAt(footer, "한도 이름", 15, 8, 110);
                first = new Slot(this, footer, 28, "첫 번째 한도", original == null ? null : original.First);
                second = new Slot(this, footer, 64, "두 번째 한도", original == null ? null : original.Second);
                status = LabelAt(footer, "공식 페이지를 열어 로그인한 뒤, 한도 비율을 페이지에서 선택해 주세요.", 15, 106, 700);
                status.Height = 36;
                status.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
                status.AutoEllipsis = true;
                var cancel = ButtonAt(footer, "취소", 787, 110, 90);
                cancel.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                cancel.DialogResult = DialogResult.Cancel;
                CancelButton = cancel;
                save = ButtonAt(footer, "연결", 888, 110, 97);
                save.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                save.BackColor = Color.FromArgb(35, 65, 65);
                save.Enabled = false;
                save.Click += (_, __) => Save();

                if (original != null) Shown += (_, __) => OpenPage();
            }

            private async void OpenPage()
            {
                Uri target;
                if (!WebDashboard.TryAddress(address.Text.Trim(), out target))
                {
                    SetStatus("공식 사용량 페이지의 HTTPS 주소를 입력해 주세요.", true);
                    return;
                }
                if (busy) return;
                busy = true;
                open.Enabled = false;
                try
                {
                    if (environment == null)
                    {
                        SetStatus("로그인 창을 준비하고 있습니다.");
                        environment = await WebDashboard.Open(browser, profile, true);
                        if (IsDisposed) return;
                        var core = browser.CoreWebView2;
                        SecureNavigation(core);
                        core.SourceChanged += (_, __) => UpdateAddress();
                        core.NavigationCompleted += (_, e) =>
                        {
                            UpdateAddress();
                            if (!e.IsSuccess && e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
                                SetStatus("페이지를 열지 못했습니다. 주소와 연결 상태를 확인해 주세요.", true);
                        };
                        core.WebMessageReceived += ReadPick;
                    }
                    ChangeDashboard(target);
                    browser.CoreWebView2.Navigate(target.AbsoluteUri);
                    SetStatus("페이지에서 로그인해 주세요. 사용량 화면으로 돌아오면 비율을 선택할 수 있습니다.");
                }
                catch (OperationCanceledException) { }
                catch (WebView2RuntimeNotFoundException) { SetStatus("Microsoft Edge WebView2 Runtime이 필요합니다.", true); }
                catch (FileNotFoundException) { SetStatus("설치된 웹 연결 구성 요소를 확인해 주세요.", true); }
                catch (InvalidOperationException) { SetStatus("웹 로그인 창을 열지 못했습니다.", true); }
                catch (COMException) { SetStatus("웹 로그인 창을 열지 못했습니다.", true); }
                finally
                {
                    busy = false;
                    if (!IsDisposed) open.Enabled = true;
                }
            }

            private void SecureNavigation(CoreWebView2 core)
            {
                core.NavigationStarting += (_, e) =>
                {
                    Uri uri;
                    e.Cancel = e.Uri != "about:blank" && !WebDashboard.TryAddress(e.Uri, out uri);
                };
                core.NewWindowRequested += OpenPopup;
            }

            private async void OpenPopup(object sender, CoreWebView2NewWindowRequestedEventArgs args)
            {
                args.Handled = true;
                var deferral = args.GetDeferral();
                var popup = new Form { Text = "서비스 로그인", StartPosition = FormStartPosition.CenterParent,
                    ClientSize = new Size(670, 670), ShowInTaskbar = false, Font = WidgetFonts.Dialog };
                var identity = new TextBox { Dock = DockStyle.Top, ReadOnly = true, TabStop = false };
                var page = new WebView2 { Dock = DockStyle.Fill };
                popup.Controls.Add(page);
                popup.Controls.Add(identity);
                try
                {
                    popup.Show(this);
                    await page.EnsureCoreWebView2Async(environment);
                    if (popup.IsDisposed) return;
                    WebDashboard.Configure(page.CoreWebView2, false);
                    SecureNavigation(page.CoreWebView2);
                    page.CoreWebView2.SourceChanged += (_, __) => identity.Text = SafeLocation(page.CoreWebView2.Source);
                    page.CoreWebView2.WindowCloseRequested += (_, __) => popup.Close();
                    args.NewWindow = page.CoreWebView2;
                }
                catch (InvalidOperationException) { popup.Dispose(); SetStatus("공식 로그인 팝업을 열지 못했습니다.", true); }
                catch (COMException) { popup.Dispose(); SetStatus("공식 로그인 팝업을 열지 못했습니다.", true); }
                finally { deferral.Complete(); }
            }

            private static string SafeLocation(string source)
            {
                Uri current;
                return WebDashboard.TryAddress(source, out current) ? current.GetLeftPart(UriPartial.Path) : "";
            }

            private void UpdateAddress()
            {
                var core = browser.CoreWebView2;
                location.Text = SafeLocation(core.Source);
                Uri current;
                var web = WebDashboard.TryAddress(core.Source, out current);
                markPage.Enabled = web && dashboard != null && current.GetLeftPart(UriPartial.Authority) ==
                    dashboard.GetLeftPart(UriPartial.Authority);
                if (!WebDashboard.SamePage(current, dashboard))
                {
                    requestId = null;
                    picking = null;
                }
                save.Enabled = WebDashboard.SamePage(current, dashboard);
            }

            private void ChangeDashboard(Uri target)
            {
                if (dashboard != null && !WebDashboard.SamePage(dashboard, target))
                {
                    first.Clear();
                    second.Clear();
                }
                dashboard = target;
            }

            private void UseCurrentPage()
            {
                Uri current;
                if (browser.CoreWebView2 == null || !WebDashboard.TryAddress(browser.CoreWebView2.Source, out current) ||
                    dashboard == null || current.GetLeftPart(UriPartial.Authority) != dashboard.GetLeftPart(UriPartial.Authority))
                    return;
                if (IsAuthCallback(current))
                {
                    SetStatus("로그인이 끝나면 사용량 화면에서 현재 페이지를 지정해 주세요.", true);
                    return;
                }
                ChangeDashboard(current);
                address.Text = current.AbsoluteUri;
                UpdateAddress();
                SetStatus("이 페이지에서 읽을 비율을 선택해 주세요.");
            }

            private static bool IsAuthCallback(Uri address)
            {
                var query = System.Web.HttpUtility.ParseQueryString(address.Query);
                return (query["code"] != null && query["state"] != null) || query["access_token"] != null || query["id_token"] != null ||
                    address.Fragment.IndexOf("access_token=", StringComparison.OrdinalIgnoreCase) >= 0;
            }

            private async void BeginPick(Slot slot, bool reset)
            {
                var core = browser.CoreWebView2;
                Uri current;
                if (core == null || !WebDashboard.TryAddress(core.Source, out current) ||
                    !WebDashboard.SamePage(current, dashboard) || IsAuthCallback(current))
                {
                    SetStatus("로그인 후 사용량 페이지를 열어 주세요.", true);
                    return;
                }
                picking = slot;
                pickingReset = reset;
                var id = Guid.NewGuid().ToString("N");
                requestId = id;
                try
                {
                    if (await WebDashboard.Pick(core, dashboard, id) == "true" && requestId == id)
                    {
                        SetStatus(reset ? "페이지에서 초기화 시각을 클릭해 주세요." :
                            "페이지에서 잔여율이나 사용률 수치를 클릭해 주세요.");
                        browser.Focus();
                    }
                }
                catch (InvalidOperationException) { SetStatus("페이지가 바뀌었습니다. 다시 선택해 주세요.", true); }
                catch (COMException) { SetStatus("페이지가 바뀌었습니다. 다시 선택해 주세요.", true); }
            }

            private void ReadPick(object sender, CoreWebView2WebMessageReceivedEventArgs args)
            {
                Uri source;
                if (requestId == null || !WebDashboard.TryAddress(args.Source, out source) ||
                    !WebDashboard.SamePage(source, dashboard)) return;
                object message;
                try { message = Json.Serializer().DeserializeObject(args.WebMessageAsJson); }
                catch (ArgumentException) { return; }
                catch (InvalidOperationException) { return; }
                if (Json.Get(message, "kind") as string != "usageWidgetPick" ||
                    Json.Get(message, "request") as string != requestId) return;
                var selector = Json.Get(message, "selector") as string;
                var text = Json.Get(message, "text") as string;
                if (string.IsNullOrEmpty(selector) || selector.Length > 512 || string.IsNullOrEmpty(text) || text.Length > 180)
                    return;
                var slot = picking;
                requestId = null;
                picking = null;
                if (pickingReset)
                {
                    if (OpenPanels.ParseReset(text, DateTimeOffset.Now, 366) == null)
                    {
                        SetStatus("읽을 수 있는 초기화 날짜나 남은 시간을 선택해 주세요.", true);
                        return;
                    }
                    slot.SetReset(selector);
                    SetStatus("초기화 시각 항목을 연결했습니다.");
                }
                else
                {
                    if (WebDashboard.ReadQuota(text, null, false, DateTimeOffset.Now) == null)
                    {
                        SetStatus("비율 수치가 표시된 부분을 다시 선택해 주세요.", true);
                        return;
                    }
                    slot.SetValue(selector);
                    SetStatus("비율을 선택했습니다. 사용한 비율이면 ‘사용률’에 표시해 주세요.");
                }
            }

            private async void Save()
            {
                var name = title.Text.Trim();
                if (name.Length == 0) { SetStatus("서비스 이름을 입력해 주세요.", true); return; }
                if (first.Selector == null && second.Selector == null)
                {
                    SetStatus("페이지에서 읽을 한도 비율을 한 개 이상 선택해 주세요.", true);
                    return;
                }
                if (busy || dashboard == null) return;
                busy = true;
                save.Enabled = open.Enabled = false;
                try
                {
                    var core = browser.CoreWebView2;
                    if (requestId != null)
                    {
                        requestId = null;
                        picking = null;
                        WebDashboard.CancelPick(core);
                    }
                    var result = new CustomSubscription
                    {
                        Id = profile, Name = name, Source = CustomSubscription.WebPage, Location = dashboard.AbsoluteUri,
                        First = first.Configuration(), Second = second.Configuration()
                    };
                    result.LastSnapshot = await WebDashboard.ReadSnapshot(core, result);
                    if (IsDisposed) return;
                    var row = result.LastSnapshot == null ? null : result.LastSnapshot.Rows[0];
                    if (row == null || first.Selector != null && row.FiveHours == null ||
                        second.Selector != null && row.Week == null)
                    {
                        SetStatus("선택한 비율을 현재 페이지에서 읽지 못했습니다. 값을 다시 지정해 주세요.", true);
                        return;
                    }
                    Subscription = result;
                    DialogResult = DialogResult.OK;
                }
                catch (InvalidOperationException) { SetStatus("페이지를 다시 열고 비율을 선택해 주세요.", true); }
                catch (COMException) { SetStatus("페이지를 다시 열고 비율을 선택해 주세요.", true); }
                finally
                {
                    busy = false;
                    if (!IsDisposed) save.Enabled = open.Enabled = true;
                }
            }

            private void SetStatus(string message, bool error = false)
            {
                if (IsDisposed) return;
                status.Text = message;
                status.ForeColor = error ? Low : SupportingText;
            }

            private static Label LabelAt(Control parent, string text, int x, int y, int width)
            {
                var label = new Label { Text = text, Bounds = new Rectangle(x, y, width, 20) };
                parent.Controls.Add(label);
                return label;
            }

            private static TextBox Entry(Control parent, string accessibleName, int x, int y, int width, string value)
            {
                var entry = new TextBox { AccessibleName = accessibleName, BackColor = Surface, ForeColor = Foreground,
                    Text = value ?? "", BorderStyle = BorderStyle.FixedSingle, MaxLength = 2048 };
                entry.SetBounds(x, y, width, 23);
                parent.Controls.Add(entry);
                return entry;
            }

            private static Button ButtonAt(Control parent, string text, int x, int y, int width)
            {
                var button = new Button { Text = text, FlatStyle = FlatStyle.Flat, BackColor = Surface, ForeColor = Foreground };
                button.FlatAppearance.BorderColor = Border;
                button.SetBounds(x, y, width, 28);
                parent.Controls.Add(button);
                return button;
            }

            private sealed class Slot
            {
                private readonly TextBox name;
                private readonly Button value, reset;
                private readonly CheckBox used;
                private string resetSelector;

                internal string Selector { get; private set; }

                internal Slot(WebDashboardEditor owner, Control parent, int y, string label, CustomQuota original)
                {
                    name = Entry(parent, label + " 이름", 15, y + 3, 130, original == null ? "" : original.Name);
                    name.MaxLength = 24;
                    value = ButtonAt(parent, "비율 선택", 155, y, 118);
                    value.AccessibleName = label + " 비율 선택";
                    value.Click += (_, __) => owner.BeginPick(this, false);
                    reset = ButtonAt(parent, "초기화 선택", 282, y, 126);
                    reset.AccessibleName = label + " 초기화 선택";
                    reset.Click += (_, __) => owner.BeginPick(this, true);
                    used = new CheckBox { Text = "사용률", AccessibleName = label + " 사용률", AutoSize = true,
                        Location = new Point(425, y + 6) };
                    parent.Controls.Add(used);
                    var clear = ButtonAt(parent, "지우기", 498, y, 74);
                    clear.AccessibleName = label + " 지정 지우기";
                    clear.Click += (_, __) => Clear();
                    if (original == null) return;
                    if (!string.IsNullOrEmpty(original.WebValueSelector)) SetValue(original.WebValueSelector);
                    if (!string.IsNullOrEmpty(original.WebResetSelector)) SetReset(original.WebResetSelector);
                    used.Checked = original.WebShowsUsed;
                }

                internal void SetValue(string selector)
                {
                    Selector = selector;
                    value.Text = "비율 다시 선택";
                }

                internal void SetReset(string selector)
                {
                    resetSelector = selector;
                    reset.Text = "초기화 다시 선택";
                }

                internal void Clear()
                {
                    Selector = resetSelector = null;
                    value.Text = "비율 선택";
                    reset.Text = "초기화 선택";
                }

                internal CustomQuota Configuration()
                {
                    if (Selector == null) return new CustomQuota { Name = "" };
                    var caption = name.Text.Trim();
                    return new CustomQuota { Name = caption.Length == 0 ? "한도" : caption, WebValueSelector = Selector,
                        WebResetSelector = resetSelector, WebShowsUsed = used.Checked };
                }
            }
        }
    }
}
