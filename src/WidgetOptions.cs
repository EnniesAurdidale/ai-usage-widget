using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.Linq;
using System.Windows.Forms;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private enum OptionsPage { Display, Cards, Overlay, Updates, Accounts }

        private void ShowOptions(OptionsPage page)
        {
            if (WindowState == FormWindowState.Minimized) ShowFromTray();
            using (var options = new OptionsWindow(this, page)) options.ShowDialog(this);
        }

        private sealed class OptionsWindow : Form
        {
            private const int PageWidth = 394;
            private const int StandardPageHeight = 262;
            private const int DisplayPageHeight = 330;
            private const int UpdatesPageHeight = 464;
            private const int CardsPageHeight = 344;
            private const int BottomInset = 14;
            private readonly Widget widget;
            private readonly Panel side = new Panel();
            private readonly Panel[] pages = new Panel[5];
            private readonly Button[] navigation = new Button[5];
            private readonly HeaderAction close = new HeaderAction(HeaderGlyph.Close, "설정 닫기");
            private readonly Font body = WidgetFonts.BoldText(10.5f, GraphicsUnit.Point);
            private readonly Font section = WidgetFonts.BoldText(10.5f, GraphicsUnit.Point);
            private readonly Font heading = WidgetFonts.BoldText(15f, GraphicsUnit.Point);
            private readonly TransparencySlider slider = new TransparencySlider();
            private readonly TextBox amount = new TextBox();
            private readonly ComboBox mascotAccount = new ComboBox
            {
                Name = "mascot-account", AccessibleName = "캐릭터와 건전지 기준 계정",
                DropDownStyle = ComboBoxStyle.DropDownList, FlatStyle = FlatStyle.Flat, MaxDropDownItems = 10,
                ForeColor = Foreground
            };
            private Panel opacityFrame;
            private ListBox accounts, cardList;
            private TextBox cardName;
            private Button cardUp, cardDown, cardHide, cardRename, cardDefaultName;
            private TrayIconGuide iconGuide;
            private Label iconGuideHeading, iconGuideHelp;
            private Label range;
            private Button save, overlayControl, passControl;
            private bool updatingOpacity;

            internal OptionsWindow(Widget widget, OptionsPage initial)
            {
                this.widget = widget;
                Text = Program.AppName + " 설정";
                BackColor = Surface;
                ForeColor = Foreground;
                Font = body;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = widget.Visible ? FormStartPosition.CenterParent : FormStartPosition.CenterScreen;
                AutoScaleDimensions = new SizeF(96, 96);
                AutoScaleMode = AutoScaleMode.Dpi;
                ClientSize = new Size(560, 330);
                KeyPreview = true;
                DoubleBuffered = true;
                TopMost = widget.overlay;

                var titleText = new Label
                {
                    Text = "위젯 설정", Font = heading, AutoSize = true, ForeColor = Foreground,
                    Location = new Point(20, 11)
                };
                titleText.MouseDown += MoveWindow;
                Controls.Add(titleText);
                close.SetBounds(510, 9, 32, 33);
                close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
                close.Click += (_, __) => Close();
                Controls.Add(close);

                side.Bounds = new Rectangle(12, 54, 130, StandardPageHeight);
                side.Anchor = AnchorStyles.Top | AnchorStyles.Bottom | AnchorStyles.Left;
                Controls.Add(side);
                var names = new[] { "화면", "카드 이름 · 순서", "오버레이", "갱신 · 아이콘", "계정 및 연결" };
                for (var i = 0; i < pages.Length; i++)
                {
                    var page = (OptionsPage)i;
                    navigation[i] = ButtonAt(side, names[i], 8, 10 + 42 * i, 114, () => SelectPage(page));
                    navigation[i].TextAlign = ContentAlignment.MiddleLeft;
                    navigation[i].Padding = new Padding(8, 0, 1, 0);
                    var height = page == OptionsPage.Display ? DisplayPageHeight :
                        page == OptionsPage.Updates ? UpdatesPageHeight :
                        page == OptionsPage.Cards ? CardsPageHeight : StandardPageHeight;
                    pages[i] = new Panel { BackColor = Card, Bounds = new Rectangle(154, 54, PageWidth, height), Visible = false };
                    Controls.Add(pages[i]);
                }

                BuildDisplay(pages[(int)OptionsPage.Display]);
                BuildCards(pages[(int)OptionsPage.Cards]);
                BuildOverlay(pages[(int)OptionsPage.Overlay]);
                BuildUpdates(pages[(int)OptionsPage.Updates]);
                BuildAccounts(pages[(int)OptionsPage.Accounts]);
                ApplySettingsSkin();
                SelectPage(initial);
            }

            private void ApplySettingsSkin()
            {
                var colors = widget.widgetColors;
                BackColor = colors.Window;
                side.BackColor = colors.OptionsSidebar;
                foreach (var page in pages) page.BackColor = colors.Panel;
                close.Colors = colors;
                slider.Colors = colors;
                opacityFrame.BackColor = colors.Frame;
                amount.Parent.BackColor = amount.BackColor = colors.Window;
                mascotAccount.BackColor = colors.PanelTop;
                accounts.BackColor = colors.Window;
                cardList.BackColor = cardName.BackColor = colors.Window;
                iconGuide.BackColor = colors.Panel;
                iconGuide.ConnectorColor = colors.Action;
                Invalidate(true);
            }

            private void SelectPage(OptionsPage current)
            {
                var page = pages[(int)current];
                var height = page.Bottom + (int)Math.Round(page.Width * (float)BottomInset / PageWidth);
                if (ClientSize.Height != height)
                {
                    ClientSize = new Size(ClientSize.Width, height);
                    if (Visible)
                    {
                        var workArea = Screen.FromRectangle(Bounds).WorkingArea;
                        Top = Math.Max(workArea.Top, Math.Min(Top, workArea.Bottom - Height));
                    }
                }
                for (var i = 0; i < pages.Length; i++)
                {
                    var selected = i == (int)current;
                    pages[i].Visible = selected;
                    StyleChoice(navigation[i], selected);
                }
                AcceptButton = current == OptionsPage.Overlay ? save : null;
                if (current == OptionsPage.Display) LoadMascotAccounts();
                if (current == OptionsPage.Cards) LoadCards(null);
                SyncOverlayButtons();
            }

            private void BuildDisplay(Panel page)
            {
                var sizes = new[] { "small", "medium", "large" };
                AddLabel(page, "UI 크기", 18, 10);
                Choices(page, new[] { "소", "중", "대" }, 18, 37, 78,
                    () => Array.IndexOf(sizes, widget.presentation.UiSize), i => widget.SetUiSize(sizes[i]));
                var layouts = new[] { "auto", "vertical", "two" };
                AddLabel(page, "카드 배치", 18, 79);
                Choices(page, new[] { "자동 1–4열", "세로 1열", "2열 고정" }, 18, 106, 104,
                    () => Array.IndexOf(layouts, widget.presentation.Arrangement), i => widget.SetArrangement(layouts[i]));
                var skins = new[] { "default", "sd" };
                AddLabel(page, "스킨", 18, 148);
                Choices(page, new[] { "기본", "SD 캐릭터" }, 18, 175, 108,
                    () => Array.IndexOf(skins, widget.presentation.Skin), i =>
                    {
                        widget.SetSkin(skins[i]);
                        ApplySettingsSkin();
                    });
                AddLabel(page, "캐릭터·건전지 기준 계정", 18, 217);
                mascotAccount.SetBounds(18, 245, 358, 28);
                mascotAccount.SelectionChangeCommitted += (_, __) =>
                {
                    var choice = mascotAccount.SelectedItem as MascotAccountChoice;
                    if (choice == null) return;
                    widget.SetMascotAccount(choice.Key);
                    if (widget.presentation.MascotAccount != choice.Key) LoadMascotAccounts();
                };
                page.Controls.Add(mascotAccount);
                ButtonAt(page, "기본 창 크기로 복원", 18, 286, 155, widget.ResetWindowSize);
            }

            private void LoadMascotAccounts()
            {
                var choices = widget.MascotAccountChoices().ToList();
                var key = widget.presentation.MascotAccount;
                var index = choices.FindIndex(choice => choice.Key == key);
                if (index < 0)
                {
                    index = choices.Count;
                    choices.Add(new MascotAccountChoice(key, "이전에 선택한 계정 · 연결 확인 필요"));
                }
                mascotAccount.BeginUpdate();
                mascotAccount.Items.Clear();
                mascotAccount.Items.AddRange(choices.ToArray());
                mascotAccount.SelectedIndex = index;
                mascotAccount.EndUpdate();
            }

            private void BuildCards(Panel page)
            {
                AddLabel(page, "카드 순서", 18, 10);
                cardList = new ListBox
                {
                    Name = "card-list", Bounds = new Rectangle(18, 38, 250, 170), AccessibleName = "사용량 카드 순서",
                    BackColor = Surface, ForeColor = Foreground, BorderStyle = BorderStyle.FixedSingle,
                    IntegralHeight = false
                };
                page.Controls.Add(cardList);
                cardUp = ButtonAt(page, "위로", 276, 38, 100, () => MoveCard(-1));
                cardDown = ButtonAt(page, "아래로", 276, 76, 100, () => MoveCard(1));
                cardHide = ButtonAt(page, "숨기기", 276, 126, 100, ToggleCardHidden);
                ButtonAt(page, "기본 순서", 276, 176, 100, () =>
                {
                    var selected = SelectedCard();
                    if (widget.ResetCardOrder()) LoadCards(selected == null ? null : selected.Key);
                });

                AddLabel(page, "선택한 카드 이름", 18, 222);
                cardName = new TextBox
                {
                    Name = "card-name", AccessibleName = "선택한 카드 이름", MaxLength = MaximumCardNameLength,
                    BackColor = Surface, ForeColor = Foreground, BorderStyle = BorderStyle.FixedSingle
                };
                cardName.SetBounds(18, 252, 250, 28);
                cardName.KeyDown += (_, e) =>
                {
                    if (e.KeyCode != Keys.Enter) return;
                    e.SuppressKeyPress = true;
                    RenameCard(cardName.Text);
                };
                page.Controls.Add(cardName);
                cardRename = ButtonAt(page, "이름 적용", 276, 250, 100, () => RenameCard(cardName.Text));
                cardDefaultName = ButtonAt(page, "기본 이름", 276, 290, 100, () => RenameCard(""));
                page.Controls.Add(new Label
                {
                    Text = "비워 두고 적용해도 기본 이름으로 돌아갑니다.", AutoSize = true,
                    MaximumSize = new Size(250, 0), ForeColor = SupportingText, Location = new Point(18, 292)
                });
                cardList.SelectedIndexChanged += (_, __) => SyncCardControls();
                LoadCards(null);
            }

            private CardChoice SelectedCard()
            {
                return cardList.SelectedItem as CardChoice;
            }

            private void LoadCards(string selectKey)
            {
                var current = SelectedCard();
                var key = selectKey ?? (current == null ? null : current.Key);
                var choices = widget.CardChoices();
                cardList.BeginUpdate();
                cardList.Items.Clear();
                cardList.Items.AddRange(choices.ToArray());
                var index = choices.FindIndex(choice => choice.Key == key);
                cardList.SelectedIndex = cardList.Items.Count == 0 ? -1 : Math.Max(0, index);
                cardList.EndUpdate();
                SyncCardControls();
            }

            private void SyncCardControls()
            {
                var selected = SelectedCard();
                var index = cardList.SelectedIndex;
                cardUp.Enabled = selected != null && index > 0;
                cardDown.Enabled = selected != null && index < cardList.Items.Count - 1;
                cardName.Enabled = cardRename.Enabled = selected != null;
                cardDefaultName.Enabled = selected != null && selected.Name != selected.DefaultName;
                cardHide.Enabled = selected != null;
                cardHide.Text = selected != null && selected.Hidden ? "다시 표시" : "숨기기";
                cardName.Text = selected == null ? "" : selected.Name;
            }

            private void MoveCard(int offset)
            {
                var selected = SelectedCard();
                var index = cardList.SelectedIndex;
                var target = index + offset;
                if (selected == null || target < 0 || target >= cardList.Items.Count) return;
                var keys = cardList.Items.Cast<CardChoice>().Select(choice => choice.Key).ToList();
                keys.RemoveAt(index);
                keys.Insert(target, selected.Key);
                if (widget.SetCardOrder(keys)) LoadCards(selected.Key);
                cardList.Focus();
            }

            private void ToggleCardHidden()
            {
                var selected = SelectedCard();
                if (selected != null && widget.SetCardHidden(selected.Key, !selected.Hidden)) LoadCards(selected.Key);
                cardList.Focus();
            }

            private void RenameCard(string name)
            {
                var selected = SelectedCard();
                if (selected == null) return;
                var trimmed = (name ?? "").Trim();
                if (widget.SetCardName(selected.Key, trimmed == selected.DefaultName ? "" : trimmed))
                    LoadCards(selected.Key);
            }

            private void BuildOverlay(Panel page)
            {
                overlayControl = ButtonAt(page, "반투명 · 항상 위", 18, 19, 144, () =>
                {
                    widget.SetOverlay(!widget.overlay);
                    TopMost = widget.overlay;
                    SyncOverlayButtons();
                });
                passControl = ButtonAt(page, "클릭 통과", 171, 19, 112, () =>
                {
                    widget.SetClickThrough(!widget.clickThrough);
                    SyncOverlayButtons();
                });
                AddLabel(page, "투명도", 18, 87);
                slider.Name = "transparency-slider";
                slider.SetBounds(18, 110, 256, 34);
                slider.Value = widget.presentation.Transparency;
                page.Controls.Add(slider);

                opacityFrame = new Panel { Bounds = new Rectangle(286, 110, 88, 32), Padding = new Padding(1) };
                var entryFace = new Panel { Dock = DockStyle.Fill, BackColor = Surface };
                opacityFrame.Controls.Add(entryFace);
                entryFace.Controls.Add(new Label
                {
                    Text = "%", ForeColor = SupportingText, Location = new Point(61, 6), AutoSize = true
                });
                amount.Name = "transparency-value";
                amount.AccessibleName = "투명도 퍼센트";
                amount.BorderStyle = BorderStyle.None;
                amount.BackColor = Surface;
                amount.ForeColor = Foreground;
                amount.TextAlign = HorizontalAlignment.Right;
                amount.MaxLength = 3;
                amount.SetBounds(8, 7, 48, 18);
                amount.Text = slider.Value.ToString(CultureInfo.InvariantCulture);
                entryFace.Controls.Add(amount);
                page.Controls.Add(opacityFrame);

                range = AddLabel(page, "0–75%", 18, 151);
                range.ForeColor = SupportingText;
                save = ButtonAt(page, "적용", 274, 198, 100, SaveTransparency);
                save.Name = "apply-transparency";
                StyleChoice(save, true);
                save.Enabled = false;
                slider.ValueChanged += (_, __) => FromSlider();
                amount.TextChanged += (_, __) => FromNumericInput();
            }

            private void BuildUpdates(Panel page)
            {
                var labels = new[] { "1분", "3분", "5분", "10분", "15분", "수동" };
                AddLabel(page, "자동 갱신", 18, 10);
                Choices(page, labels, 18, 38, 51, () => Array.IndexOf(RefreshIntervals, widget.refreshMinutes),
                    i => widget.SetRefreshMinutes(RefreshIntervals[i]));
                AddLabel(page, "알림 영역 아이콘", 18, 81);
                ButtonAt(page, "Windows 아이콘 위치 설정", 186, 76, 190, widget.OpenTaskbarSettings);
                Choices(page, new[] { "항상 표시", "접을 때만 표시" }, 18, 110, 126,
                    () => widget.trayMode == TrayMode.Always ? 0 : 1,
                    i => widget.SetTrayMode(i == 0 ? TrayMode.Always : TrayMode.Folded));

                AddLabel(page, "아이콘 모양", 18, 150);
                Choices(page, new[] { "사용량 막대", "SD 캐릭터" }, 18, 178, 126,
                    () => widget.CharacterTray ? 1 : 0,
                    i =>
                    {
                        widget.SetTrayAppearance(i == 1 ? "character" : "bars");
                        UpdateTrayIconHelp();
                    });

                iconGuideHeading = AddLabel(page, "", 18, 218);
                var values = new[] { 100d, 72d, 44d, 15d, 0d };
                var example = widget.BuildTraySummary(Storage.Now).Select((meter, index) => new TrayMeter
                {
                    Name = meter.Name, Value = values[index]
                }).ToArray();
                iconGuide = new TrayIconGuide(example)
                {
                    Name = "tray-icon-guide", Bounds = new Rectangle(18, 247, TrayIconGuide.LogicalWidth, TrayIconGuide.LogicalHeight)
                };
                page.Controls.Add(iconGuide);
                iconGuideHelp = new Label
                {
                    Name = "tray-meter-help", Location = new Point(18, 408), AutoSize = true,
                    MaximumSize = new Size(358, 0), ForeColor = SupportingText
                };
                page.Controls.Add(iconGuideHelp);
                UpdateTrayIconHelp();
            }

            private void UpdateTrayIconHelp()
            {
                var character = widget.CharacterTray;
                iconGuideHeading.Text = character ? "SD 캐릭터 표정" : "막대 아이콘 예시와 읽는 법";
                iconGuide.SetCharacterMode(character);
                iconGuideHelp.Text = character ?
                    "화면 탭에서 고른 기준 계정의 잔여율을 반영합니다." + Environment.NewLine +
                    "마우스를 올리면 계정별 잔여율과 초기화 시간이 보입니다." :
                    "계정마다 5시간·주간 중 더 낮은 잔여율을 표시합니다." + Environment.NewLine +
                    "길수록 여유가 많습니다. 마우스를 올리면 비율이 보입니다.";
            }

            private void BuildAccounts(Panel page)
            {
                AddLabel(page, "추가로 연결한 계정", 18, 18);
                var list = new ListBox
                {
                    Bounds = new Rectangle(18, 43, 358, 105), AccessibleName = "추가로 연결한 계정 목록",
                    BackColor = Surface, ForeColor = Foreground, BorderStyle = BorderStyle.FixedSingle,
                    IntegralHeight = false, DisplayMember = "Name"
                };
                accounts = list;
                page.Controls.Add(list);
                Button edit = null, remove = null;
                Action<int> reload = index =>
                {
                    list.Items.Clear();
                    foreach (var entry in widget.subscriptions) list.Items.Add(entry);
                    if (list.Items.Count != 0 && index >= 0) list.SelectedIndex = Math.Min(index, list.Items.Count - 1);
                    edit.Enabled = remove.Enabled = list.SelectedIndex >= 0;
                };
                var add = ButtonAt(page, "서비스 연결", 18, 159, 109, () =>
                {
                    if (widget.ConnectService(this)) reload(widget.subscriptions.Count - 1);
                });
                Action editSelected = () =>
                {
                    var selected = list.SelectedItem as CustomSubscription;
                    if (selected == null) return;
                    var changed = selected.ServiceAccount ? widget.ConnectService(this, selected) :
                        selected.WebAccount ? widget.EditWebAccount(this, selected) : widget.EditSubscription(this, selected);
                    if (changed) reload(list.SelectedIndex);
                };
                edit = ButtonAt(page, "관리", 136, 159, 89, editSelected);
                remove = ButtonAt(page, "연결 해제", 233, 159, 91, () =>
                {
                    var selected = list.SelectedItem as CustomSubscription;
                    if (selected != null && widget.RemoveSubscription(this, selected)) reload(list.SelectedIndex);
                });
                list.SelectedIndexChanged += (_, __) =>
                {
                    var selected = list.SelectedItem as CustomSubscription;
                    edit.Enabled = remove.Enabled = selected != null;
                    edit.Text = selected == null ? "관리" : selected.ServiceAccount ? "다시 로그인" :
                        selected.WebAccount ? "다시 연결" : "편집";
                };
                list.DoubleClick += (_, __) => editSelected();
                reload(-1);
                var web = ButtonAt(page, "새 웹 서비스 추가", 18, 212, 127, () =>
                {
                    if (widget.EditWebAccount(this, null)) reload(widget.subscriptions.Count - 1);
                });
                var manual = ButtonAt(page, "수동 · JSON 등록", 151, 212, 130, () =>
                {
                    if (widget.EditSubscription(this, null)) reload(widget.subscriptions.Count - 1);
                });
                if (widget.subscriptionLoadError)
                {
                    add.Enabled = web.Enabled = manual.Enabled = false;
                    list.Visible = false;
                    AddLabel(page, "저장된 구독 설정을 읽지 못했습니다.", 18, 48).ForeColor = Low;
                }
                Button builtIn = null;
                builtIn = ButtonAt(page, "기존 연결", 287, 212, 89, () =>
                {
                    var connections = new ContextMenuStrip();
                    connections.Renderer = new WidgetMenuRenderer(widget.widgetColors);
                    connections.Font = WidgetFonts.Dialog;
                    connections.ForeColor = Foreground;
                    connections.BackColor = widget.widgetColors.Panel;
                    widget.AddBuiltInConnections(connections.Items);
                    connections.Closed += (_, __) => BeginInvoke((Action)(() => connections.Dispose()));
                    connections.Show(builtIn, new Point(0, builtIn.Height));
                });
            }

            private void SyncOverlayButtons()
            {
                if (overlayControl == null) return;
                StyleChoice(overlayControl, widget.overlay);
                StyleChoice(passControl, widget.clickThrough);
                passControl.Enabled = widget.overlay;
            }

            private static bool ParseTransparency(string input, out int number)
            {
                return int.TryParse(input, NumberStyles.None, CultureInfo.InvariantCulture, out number) &&
                    number >= 0 && number <= MaximumTransparency;
            }

            private void FromSlider()
            {
                if (updatingOpacity) return;
                updatingOpacity = true;
                amount.Text = slider.Value.ToString(CultureInfo.InvariantCulture);
                updatingOpacity = false;
                PreviewTransparency(slider.Value);
            }

            private void FromNumericInput()
            {
                if (updatingOpacity) return;
                int value;
                if (!ParseTransparency(amount.Text, out value))
                {
                    range.Text = "0–75 사이의 숫자를 입력해 주세요.";
                    range.ForeColor = Low;
                    save.Enabled = false;
                    return;
                }
                updatingOpacity = true;
                slider.Value = value;
                updatingOpacity = false;
                PreviewTransparency(value);
            }

            private void PreviewTransparency(int value)
            {
                range.Text = "0–75%";
                range.ForeColor = SupportingText;
                widget.opacityPreview = value;
                widget.ApplyOverlay();
                save.Enabled = value != widget.presentation.Transparency;
            }

            private void SaveTransparency()
            {
                int value;
                if (!ParseTransparency(amount.Text, out value)) return;
                var previous = widget.presentation.Transparency;
                widget.presentation.Transparency = value;
                if (!widget.SavePresentation())
                {
                    widget.presentation.Transparency = previous;
                    return;
                }
                widget.opacityPreview = null;
                widget.ApplyOverlay();
                save.Enabled = false;
                range.Text = "저장됨";
                range.ForeColor = Accent;
            }

            protected override void OnFormClosed(FormClosedEventArgs e)
            {
                var preview = widget.opacityPreview;
                if (preview.HasValue && !widget.IsDisposed && !widget.closing)
                {
                    widget.opacityPreview = null;
                    widget.ApplyOverlay();
                }
                base.OnFormClosed(e);
            }

            protected override void OnShown(EventArgs e)
            {
                base.OnShown(e);
                using (var graphics = CreateGraphics()) close.UiScale = graphics.DpiX / 96f;
            }

            protected override void OnResize(EventArgs e)
            {
                base.OnResize(e);
                if (ClientSize.Width < 20 || ClientSize.Height < 20) return;
                using (var frame = Rounded(new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), 12))
                    Region = new Region(frame);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                base.OnPaint(e);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                using (var frame = Rounded(new RectangleF(.5f, .5f, ClientSize.Width - 1, ClientSize.Height - 1), 12))
                using (var edge = new Pen(widget.widgetColors.Frame)) e.Graphics.DrawPath(edge, frame);
                using (var line = new Pen(widget.widgetColors.Track)) e.Graphics.DrawLine(line, 12, 46, ClientSize.Width - 12, 46);
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Y < 46) MoveWindow(this, e);
            }

            private void MoveWindow(object sender, MouseEventArgs e)
            {
                if (e.Button != MouseButtons.Left) return;
                ReleaseCapture();
                SendMessage(Handle, 0xA1, new IntPtr(2), IntPtr.Zero);
            }

            protected override bool ProcessDialogKey(Keys keys)
            {
                if (keys == Keys.Escape) { Close(); return true; }
                return base.ProcessDialogKey(keys);
            }

            protected override void Dispose(bool disposing)
            {
                base.Dispose(disposing);
                if (disposing)
                {
                    body.Dispose();
                    section.Dispose();
                    heading.Dispose();
                }
            }

            private Label AddLabel(Control page, string text, int x, int y)
            {
                var label = new Label { Text = text, Font = section, AutoSize = true,
                    ForeColor = Foreground, Location = new Point(x, y) };
                page.Controls.Add(label);
                return label;
            }

            private static Button ButtonAt(Control page, string text, int x, int y, int width, Action click)
            {
                var button = new OptionButton { Text = text, Cursor = Cursors.Hand };
                button.SetBounds(x, y, width, 32);
                StyleChoice(button, false);
                button.Click += (_, __) => click();
                page.Controls.Add(button);
                return button;
            }

            private static void StyleChoice(Button button, bool selected)
            {
                var option = (OptionButton)button;
                option.Selected = selected;
                option.Invalidate();
            }

            private static void Choices(Control page, string[] names, int x, int y, int width,
                Func<int> selection, Action<int> choose)
            {
                var buttons = new Button[names.Length];
                for (var i = 0; i < names.Length; i++)
                {
                    var choice = i;
                    buttons[i] = ButtonAt(page, names[i], x + (width + 6) * i, y, width, () =>
                    {
                        choose(choice);
                        for (var current = 0; current < buttons.Length; current++)
                            StyleChoice(buttons[current], current == selection());
                    });
                    StyleChoice(buttons[i], i == selection());
                }
            }

            private sealed class OptionButton : Button
            {
                internal bool Selected;
                private bool hovered;

                internal OptionButton()
                {
                    FlatStyle = FlatStyle.Flat;
                    UseVisualStyleBackColor = false;
                    SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                }

                protected override void OnMouseEnter(EventArgs e)
                {
                    base.OnMouseEnter(e);
                    hovered = true;
                    Invalidate();
                }

                protected override void OnMouseLeave(EventArgs e)
                {
                    base.OnMouseLeave(e);
                    hovered = false;
                    Invalidate();
                }

                protected override void OnPaint(PaintEventArgs e)
                {
                    var g = e.Graphics;
                    var window = FindForm() as OptionsWindow;
                    var colors = window == null ? SurfaceColors.Basic : window.widget.widgetColors;
                    g.Clear(Parent == null ? colors.Panel : Parent.BackColor);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    var bounds = new RectangleF(.5f, .5f, Width - 1, Height - 1);
                    var edge = Focused && ShowFocusCues ? Accent : Enabled && Selected ?
                        colors.OptionsSelectedFrame : colors.Frame;
                    using (var shape = Rounded(bounds, 6))
                    using (var background = new SolidBrush(!Enabled ? colors.Panel :
                        Selected ? colors.OptionsSelected : hovered ? colors.Track : colors.PanelTop))
                    using (var outline = new Pen(edge))
                    {
                        g.FillPath(background, shape);
                        g.DrawPath(outline, shape);
                    }
                    var left = TextAlign == ContentAlignment.MiddleLeft;
                    var textBounds = new Rectangle(left ? 10 : 3, 0, Width - (left ? 16 : 6), Height);
                    var alignment = left ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter;
                    TextRenderer.DrawText(g, Text, Font, textBounds, !Enabled ? Muted : Selected ? Accent : Foreground,
                        alignment | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                        TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
                }
            }
        }

        private sealed class TransparencySlider : Control
        {
            private int current;
            internal event EventHandler ValueChanged;
            internal SurfaceColors Colors = SurfaceColors.Basic;

            internal TransparencySlider()
            {
                SetStyle(ControlStyles.Selectable | ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                    ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
                AccessibleName = "오버레이 투명도 슬라이더";
                AccessibleRole = AccessibleRole.Slider;
                TabStop = true;
                Cursor = Cursors.Hand;
            }

            internal int Value
            {
                get { return current; }
                set
                {
                    var next = Math.Max(0, Math.Min(MaximumTransparency, value));
                    if (current == next) return;
                    current = next;
                    AccessibleDescription = next + "%";
                    Invalidate();
                    var changed = ValueChanged;
                    if (changed != null) changed(this, EventArgs.Empty);
                }
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var radius = Height * .24f;
                var track = new RectangleF(radius, Height / 2f - 3f, Math.Max(1, Width - radius * 2), 6);
                var thumb = track.Left + track.Width * current / MaximumTransparency;
                using (var path = Rounded(track, 3))
                using (var brush = new SolidBrush(Colors.Track)) g.FillPath(brush, path);
                if (thumb > track.Left)
                {
                    var active = RectangleF.FromLTRB(track.Left, track.Top, thumb, track.Bottom);
                    using (var path = Rounded(active, 3))
                    using (var brush = new LinearGradientBrush(active, Colors.GaugeStart, Accent, LinearGradientMode.Horizontal))
                        g.FillPath(brush, path);
                }
                using (var brush = new SolidBrush(Foreground))
                    g.FillEllipse(brush, thumb - radius, Height / 2f - radius, radius * 2, radius * 2);
                if (Focused && ShowFocusCues)
                    using (var pen = new Pen(Accent)) g.DrawEllipse(pen, thumb - radius - 2, Height / 2f - radius - 2,
                        radius * 2 + 4, radius * 2 + 4);
            }

            private void SlideTo(int x)
            {
                var edge = Height * .24f;
                Value = (int)Math.Round(MaximumTransparency * (x - edge) / Math.Max(1, Width - edge * 2));
            }

            protected override void OnMouseDown(MouseEventArgs e)
            {
                base.OnMouseDown(e);
                if (e.Button != MouseButtons.Left) return;
                Focus();
                Capture = true;
                SlideTo(e.X);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                base.OnMouseMove(e);
                if (Capture && e.Button == MouseButtons.Left) SlideTo(e.X);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (Capture && e.Button == MouseButtons.Left) { SlideTo(e.X); Capture = false; }
            }

            protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
            protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

            protected override bool IsInputKey(Keys keyData)
            {
                var key = keyData & Keys.KeyCode;
                return key == Keys.Left || key == Keys.Right || key == Keys.Home || key == Keys.End || base.IsInputKey(keyData);
            }

            protected override void OnKeyDown(KeyEventArgs e)
            {
                base.OnKeyDown(e);
                switch (e.KeyCode)
                {
                    case Keys.Left: Value--; break;
                    case Keys.Right: Value++; break;
                    case Keys.Home: Value = 0; break;
                    case Keys.End: Value = MaximumTransparency; break;
                    default: return;
                }
                e.Handled = true;
            }
        }
    }
}
