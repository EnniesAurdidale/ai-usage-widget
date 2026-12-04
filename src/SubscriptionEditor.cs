using System;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows.Forms;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private sealed class SubscriptionEditor : Form
        {
            private readonly CustomSubscription original;
            private readonly TextBox name, location, token;
            private readonly ComboBox source, format;
            private readonly Label locationLabel, tokenLabel, formatLabel, quotaHelp, status;
            private readonly Button browse, save, cancel;
            private readonly Panel quotas = new Panel();
            private readonly Label valueHeading, resetHeading;
            private readonly Slot first, second;

            internal CustomSubscription Subscription { get; private set; }

            internal SubscriptionEditor(CustomSubscription original)
            {
                this.original = original;
                Text = original == null ? "구독 추가" : "구독 편집";
                BackColor = Surface;
                ForeColor = Foreground;
                Font = WidgetFonts.Dialog;
                FormBorderStyle = FormBorderStyle.FixedDialog;
                StartPosition = FormStartPosition.CenterParent;
                ShowInTaskbar = false;
                MaximizeBox = MinimizeBox = false;
                AutoScaleMode = AutoScaleMode.Dpi;
                AutoScaleDimensions = new SizeF(96, 96);

                LabelAt(this, "구독 이름", 18, 20);
                name = Entry(this, "구독 이름", 138, 17, 478);
                name.MaxLength = 64;
                name.Text = original == null ? "" : original.Name;
                LabelAt(this, "조회 방식", 18, 57);
                source = Choice(this, "조회 방식", 138, 54, 246, "수동 입력", "로컬 JSON 파일", "HTTPS JSON 주소");
                locationLabel = LabelAt(this, "JSON 파일", 18, 94);
                location = Entry(this, "JSON 파일 또는 HTTPS 주소", 138, 91, 478);
                location.Text = original == null ? "" : original.Location ?? "";
                browse = ButtonAt(this, "찾아보기", 525, 89, 91, ChooseFile);
                tokenLabel = LabelAt(this, "Bearer 토큰 (선택)", 18, 130);
                token = Entry(this, "Bearer 토큰", 138, 127, 478);
                token.UseSystemPasswordChar = true;
                formatLabel = LabelAt(this, "JSON 값 형식", 18, 166);
                format = Choice(this, "JSON 값 형식", 138, 163, 246,
                    "남은 비율 (0–100)", "남은 비율 (0–1)", "사용한 비율 (0–100)", "사용한 비율 (0–1)");
                format.SelectedIndex = original == null ? 0 : Math.Max(0, Math.Min(3, original.PercentFormat));

                quotas.SetBounds(18, 207, 600, 112);
                Controls.Add(quotas);
                LabelAt(quotas, "한도 이름", 0, 3);
                valueHeading = LabelAt(quotas, "잔여율 (%)", 142, 3);
                resetHeading = LabelAt(quotas, "초기화 (선택)", 365, 3);
                first = new Slot(quotas, "첫 번째 한도", 24, original == null ? null : original.First);
                second = new Slot(quotas, "두 번째 한도", 55, original == null ? null : original.Second);
                var cached = original == null || original.LastSnapshot == null || original.LastSnapshot.Rows == null ||
                    original.LastSnapshot.Rows.Count == 0 ? null : original.LastSnapshot.Rows[0];
                if (original != null && original.Source == CustomSubscription.Manual && cached != null)
                {
                    first.SetManual(cached.FiveHours);
                    second.SetManual(cached.Week);
                }
                quotaHelp = LabelAt(quotas, "", 0, 88);
                quotaHelp.ForeColor = SupportingText;

                status = LabelAt(this, "", 18, 328);
                status.ForeColor = Low;
                status.AutoSize = false;
                status.Size = new Size(600, 37);
                cancel = ButtonAt(this, "취소", 436, 371, 84, () => DialogResult = DialogResult.Cancel);
                save = ButtonAt(this, "저장", 532, 371, 84, Save);
                save.BackColor = Color.FromArgb(35, 65, 65);
                AcceptButton = save;
                CancelButton = cancel;
                source.SelectedIndexChanged += (_, __) => UpdateSource();
                source.SelectedIndex = original == null || original.Source == CustomSubscription.Manual ? 0 :
                    original.Source == CustomSubscription.FileJson ? 1 : 2;
                if (original != null && original.Source == CustomSubscription.HttpsJson)
                {
                    try { token.Text = original.ReadToken(); }
                    catch (CryptographicException) { status.Text = "저장된 토큰을 읽지 못했습니다. 다시 입력해 주세요."; }
                    catch (FormatException) { status.Text = "저장된 토큰을 읽지 못했습니다. 다시 입력해 주세요."; }
                }
            }

            private void UpdateSource()
            {
                var manual = source.SelectedIndex == 0;
                var file = source.SelectedIndex == 1;
                var https = source.SelectedIndex == 2;
                locationLabel.Text = file ? "JSON 파일" : "HTTPS 주소";
                locationLabel.Visible = location.Visible = !manual;
                location.Width = file ? 378 : 478;
                browse.Visible = file;
                token.Visible = tokenLabel.Visible = https;
                format.Visible = formatLabel.Visible = !manual;
                format.Top = file ? 127 : 163;
                formatLabel.Top = format.Top + 3;
                quotas.Top = manual ? 97 : file ? 170 : 207;
                status.Top = quotas.Bottom + 9;
                cancel.Top = save.Top = status.Bottom + 5;
                ClientSize = new Size(634, save.Bottom + 17);
                valueHeading.Text = manual ? "잔여율 (%)" : "잔여율 JSON 경로";
                resetHeading.Text = manual ? "초기화 (선택)" : "초기화 JSON 경로 (선택)";
                quotaHelp.Text = manual ? "초기화 입력 예시  2026-12-07 12:21 (PC의 현지 시각)" :
                    "경로 예시  usage.week.remainingPercent  ·  배열은 groups.0.remainingPercent";
                first.ShowMode(manual);
                second.ShowMode(manual);
                status.Text = "";
            }

            private void ChooseFile()
            {
                using (var dialog = new OpenFileDialog
                {
                    Filter = "JSON 파일 (*.json)|*.json|모든 파일 (*.*)|*.*",
                    CheckFileExists = true, RestoreDirectory = true, Title = "사용량 JSON 파일 선택"
                })
                    if (dialog.ShowDialog(this) == DialogResult.OK) location.Text = dialog.FileName;
            }

            private void Save()
            {
                var manual = source.SelectedIndex == 0;
                var file = source.SelectedIndex == 1;
                var title = name.Text.Trim();
                var input = location.Text.Trim();
                if (title.Length == 0) { status.Text = "구독 이름을 입력해 주세요."; return; }
                if (file && (!File.Exists(input) || !Path.IsPathRooted(input)))
                {
                    status.Text = "사용량을 읽을 JSON 파일을 선택해 주세요.";
                    return;
                }
                Uri address;
                if (!manual && !file && !CustomSubscription.UsageAddress(input, out address))
                {
                    status.Text = "사용량 JSON을 반환하는 HTTPS 주소를 입력해 주세요.";
                    return;
                }
                CustomQuota firstConfig, secondConfig;
                QuotaWindow firstValue, secondValue;
                if (!first.Read(manual, out firstConfig, out firstValue) ||
                    !second.Read(manual, out secondConfig, out secondValue))
                {
                    status.Text = manual ? "한도 이름과 0–100 사이 잔여율, 초기화 날짜 형식을 확인해 주세요." :
                        "추가할 한도마다 이름과 잔여율 JSON 경로를 입력해 주세요.";
                    return;
                }
                if (firstConfig.Name.Length == 0 && secondConfig.Name.Length == 0)
                {
                    status.Text = "한도를 한 개 이상 입력해 주세요.";
                    return;
                }

                var result = new CustomSubscription
                {
                    Id = original == null ? Guid.NewGuid().ToString("N") : original.Id,
                    Name = title,
                    Source = manual ? CustomSubscription.Manual : file ? CustomSubscription.FileJson : CustomSubscription.HttpsJson,
                    Location = manual ? null : input,
                    PercentFormat = format.SelectedIndex,
                    First = firstConfig,
                    Second = secondConfig
                };
                if (result.Source == CustomSubscription.HttpsJson)
                {
                    try
                    {
                        var bearer = token.Text.Trim();
                        result.ProtectedToken = original != null && bearer == original.ReadToken() ?
                            original.ProtectedToken : CustomSubscription.ProtectToken(bearer);
                    }
                    catch (CryptographicException) { result.ProtectedToken = ProtectNewToken(); }
                    catch (FormatException) { result.ProtectedToken = ProtectNewToken(); }
                    if (result.ProtectedToken == null && token.Text.Trim().Length > 0) return;
                }
                if (manual) result.LastSnapshot = result.CreateSnapshot(firstValue, secondValue, Storage.Now);
                else if (result.SameAutomaticSource(original)) result.LastSnapshot = original.LastSnapshot;

                Subscription = result;
                DialogResult = DialogResult.OK;
            }

            private string ProtectNewToken()
            {
                try { return CustomSubscription.ProtectToken(token.Text.Trim()); }
                catch (CryptographicException) { status.Text = "Windows에서 토큰을 저장하지 못했습니다."; return null; }
            }

            private sealed class Slot
            {
                private readonly TextBox title, percent, date, percentPath, resetPath;

                internal Slot(Control parent, string label, int y, CustomQuota previous)
                {
                    title = Entry(parent, label + " 이름", 0, y, 128);
                    title.MaxLength = 24;
                    percent = Entry(parent, label + " 잔여율", 142, y, 207);
                    date = Entry(parent, label + " 초기화 시각", 365, y, 233);
                    percentPath = Entry(parent, label + " 잔여율 JSON 경로", 142, y, 207);
                    resetPath = Entry(parent, label + " 초기화 JSON 경로", 365, y, 233);
                    if (previous == null) return;
                    title.Text = previous.Name ?? "";
                    percentPath.Text = previous.PercentPath ?? "";
                    resetPath.Text = previous.ResetPath ?? "";
                }

                internal void ShowMode(bool manual)
                {
                    percent.Visible = date.Visible = manual;
                    percentPath.Visible = resetPath.Visible = !manual;
                }

                internal void SetManual(QuotaWindow value)
                {
                    if (value == null) return;
                    percent.Text = value.Percent.HasValue ? value.Percent.Value.ToString("0.##", CultureInfo.InvariantCulture) : "";
                    if (value.Reset.HasValue)
                        date.Text = DateTimeOffset.FromUnixTimeSeconds(value.Reset.Value).ToLocalTime()
                            .ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
                }

                internal bool Read(bool manual, out CustomQuota quota, out QuotaWindow value)
                {
                    var titleText = title.Text.Trim();
                    var valueText = (manual ? percent.Text : percentPath.Text).Trim();
                    var resetText = (manual ? date.Text : resetPath.Text).Trim();
                    quota = new CustomQuota { Name = titleText };
                    value = null;
                    if (titleText.Length == 0) return valueText.Length == 0 && resetText.Length == 0;
                    if (valueText.Length == 0) return false;
                    if (!manual)
                    {
                        quota.PercentPath = valueText;
                        quota.ResetPath = resetText;
                        return true;
                    }
                    var amount = Json.Number(valueText.TrimEnd('%'));
                    if (!amount.HasValue || amount.Value < 0 || amount.Value > 100) return false;
                    var timestamp = default(DateTimeOffset);
                    if (resetText.Length > 0 && !DateTimeOffset.TryParse(resetText, CultureInfo.CurrentCulture,
                        DateTimeStyles.AssumeLocal, out timestamp)) return false;
                    value = new QuotaWindow { Percent = amount, Reset = resetText.Length == 0 ? (long?)null : timestamp.ToUnixTimeSeconds() };
                    return true;
                }
            }

            private static Label LabelAt(Control parent, string text, int x, int y)
            {
                var label = new Label { Text = text, AutoSize = true, Location = new Point(x, y) };
                parent.Controls.Add(label);
                return label;
            }

            private static TextBox Entry(Control parent, string label, int x, int y, int width)
            {
                var box = new TextBox { AccessibleName = label, BackColor = Card, ForeColor = Foreground,
                    BorderStyle = BorderStyle.FixedSingle, MaxLength = 2048 };
                box.SetBounds(x, y, width, 23);
                parent.Controls.Add(box);
                return box;
            }

            private static ComboBox Choice(Control parent, string label, int x, int y, int width, params string[] items)
            {
                var box = new ComboBox { AccessibleName = label, BackColor = Card, ForeColor = Foreground,
                    DropDownStyle = ComboBoxStyle.DropDownList };
                box.Items.AddRange(items);
                box.SetBounds(x, y, width, 23);
                parent.Controls.Add(box);
                return box;
            }

            private static Button ButtonAt(Control parent, string text, int x, int y, int width, Action click)
            {
                var button = new Button { Text = text, BackColor = Card, ForeColor = Foreground, FlatStyle = FlatStyle.Flat };
                button.FlatAppearance.BorderColor = Border;
                button.SetBounds(x, y, width, 29);
                button.Click += (_, __) => click();
                parent.Controls.Add(button);
                return button;
            }
        }
    }
}
