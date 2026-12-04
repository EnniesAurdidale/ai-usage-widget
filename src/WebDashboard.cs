using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace UsageWidget
{
    internal static class WebDashboard
    {
        private static readonly Regex Percentage = new Regex(@"(?<![\d.,])(\d{1,3}(?:[.,]\d+)?)\s*%",
            RegexOptions.CultureInvariant);

        private const string PageFunctions = @"
            const samePage = (expected) => {
                const target = new URL(expected);
                const trim = (path) => path.replace(/\/+$/, '');
                return location.origin === target.origin && trim(location.pathname) === trim(target.pathname)
                    && location.search === target.search && location.hash === target.hash;
            };
            const visibleText = (node) => {
                if (!(node instanceof HTMLElement) ||
                    node.closest('input, textarea, select, [contenteditable=true], [role=textbox]')) return null;
                if (!node.getClientRects().length || getComputedStyle(node).visibility !== 'visible') return null;
                if (node.matches('[role=progressbar], progress, meter')) {
                    const read = (a, b, fallback) => Number(node.getAttribute(a) ?? node.getAttribute(b) ?? fallback);
                    const value = read('aria-valuenow', 'value', NaN);
                    const max = read('aria-valuemax', 'max', node.matches('progress, meter') ? 1 : 100);
                    const min = read('aria-valuemin', 'min', 0);
                    if (max > min && value >= min && value <= max)
                        return ((value - min) / (max - min) * 100).toFixed(4) + '%';
                }
                const text = (node.innerText || '').trim();
                return text.length > 0 && text.length <= 180 ? text : null;
            };";

        internal static bool TryAddress(string input, out Uri address)
        {
            return Uri.TryCreate(input, UriKind.Absolute, out address) && address.Scheme == Uri.UriSchemeHttps &&
                address.Host.Length > 0 && address.UserInfo.Length == 0;
        }

        internal static bool SamePage(Uri current, Uri target)
        {
            return current != null && target != null && current.Scheme == target.Scheme &&
                string.Equals(current.Host, target.Host, StringComparison.OrdinalIgnoreCase) && current.Port == target.Port &&
                current.AbsolutePath.TrimEnd('/') == target.AbsolutePath.TrimEnd('/') &&
                current.Query == target.Query && current.Fragment == target.Fragment;
        }

        internal static string ProfileDirectory(string id)
        {
            Guid profile;
            if (!Guid.TryParseExact(id, "N", out profile)) throw new ArgumentException();
            return Path.Combine(Storage.DirectoryPath, "web-accounts", profile.ToString("N"));
        }

        internal static async Task<CoreWebView2Environment> Open(WebView2 view, string id, bool messages)
        {
            var environment = await CoreWebView2Environment.CreateAsync(null, ProfileDirectory(id));
            if (view.IsDisposed) throw new OperationCanceledException();
            await view.EnsureCoreWebView2Async(environment);
            if (view.IsDisposed) throw new OperationCanceledException();
            Configure(view.CoreWebView2, messages);
            return environment;
        }

        internal static void Configure(CoreWebView2 core, bool messages)
        {
            core.Settings.AreHostObjectsAllowed = false;
            core.Settings.IsWebMessageEnabled = messages;
            core.Settings.IsPasswordAutosaveEnabled = false;
        }

        internal static async Task<QuotaResult> Query(CustomSubscription subscription, CancellationToken token)
        {
            Uri address;
            if (!TryAddress(subscription.Location, out address)) return Failure("사용량 페이지 주소를 확인해 주세요.");
            using (var host = new Form { ShowInTaskbar = false, ClientSize = new System.Drawing.Size(980, 700) })
            using (var browser = new WebView2 { Dock = DockStyle.Fill })
            {
                try
                {
                    host.Controls.Add(browser);
                    var windowHandle = host.Handle;
                    var browserHandle = browser.Handle;
                    var open = Open(browser, subscription.Id, false);
                    var timeout = Task.Delay(18000, token);
                    if (await Task.WhenAny(open, timeout) != open)
                    {
                        ObserveError(open);
                        return token.IsCancellationRequested ? new QuotaResult() : Failure("웹 사용량 창을 시작하지 못했습니다.");
                    }
                    await open;
                    token.ThrowIfCancellationRequested();
                    var core = browser.CoreWebView2;
                    // Silent refresh stays on the page selected by the user. Expired sign-ins are resumed in the editor.
                    core.NavigationStarting += (_, e) =>
                    {
                        Uri destination;
                        e.Cancel = !TryAddress(e.Uri, out destination) || !SamePage(destination, address);
                    };
                    core.NewWindowRequested += (_, e) => e.Handled = true;
                    core.Navigate(address.AbsoluteUri);
                    Snapshot latest = null;
                    for (var attempt = 0; attempt < 12 && !timeout.IsCompleted; attempt++)
                    {
                        await Task.WhenAny(Task.Delay(750, token), timeout);
                        token.ThrowIfCancellationRequested();
                        if (timeout.IsCompleted) break;
                        var read = ReadSnapshot(core, subscription);
                        if (await Task.WhenAny(read, timeout) != read) { ObserveError(read); break; }
                        var snapshot = await read;
                        if (snapshot == null) continue;
                        latest = snapshot;
                        var row = snapshot.Rows[0];
                        if ((string.IsNullOrEmpty(subscription.First.WebValueSelector) || row.FiveHours != null) &&
                            (string.IsNullOrEmpty(subscription.Second.WebValueSelector) || row.Week != null)) break;
                    }
                    return latest == null ? Failure("웹 사용량을 읽지 못했습니다. 계정 및 연결에서 다시 로그인하거나 항목을 지정해 주세요.") :
                        new QuotaResult { Snapshot = latest };
                }
                catch (OperationCanceledException) { return new QuotaResult(); }
                catch (InvalidOperationException) { return Failure("웹 사용량 창을 열지 못했습니다."); }
                catch (COMException) { return Failure("웹 사용량 창을 열지 못했습니다."); }
                catch (WebView2RuntimeNotFoundException) { return Failure("웹 연결에 Microsoft Edge WebView2 Runtime이 필요합니다."); }
                catch (FileNotFoundException) { return Failure("설치된 웹 연결 구성 요소를 확인해 주세요."); }
                catch (ArgumentException) { return Failure("웹 연결 설정을 확인해 주세요."); }
            }
        }

        private static void ObserveError(Task task)
        {
            task.ContinueWith(result => { var error = result.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
        }

        internal static async Task<Snapshot> ReadSnapshot(CoreWebView2 core, CustomSubscription subscription)
        {
            Uri actual, target;
            if (!TryAddress(core.Source, out actual) || !TryAddress(subscription.Location, out target) ||
                !SamePage(actual, target)) return null;
            var serializer = Json.Serializer();
            var selectors = serializer.Serialize(new[] { subscription.First.WebValueSelector, subscription.First.WebResetSelector,
                subscription.Second.WebValueSelector, subscription.Second.WebResetSelector });
            var script = "(() => {" + PageFunctions +
                "if (!samePage(" + serializer.Serialize(target.AbsoluteUri) + ")) return null;" +
                "return " + selectors + ".map(selector => selector ? visibleText(document.querySelector(selector)) : null); })()";
            var output = await core.ExecuteScriptAsync(script);
            var labels = serializer.Deserialize<string[]>(output);
            if (labels == null || labels.Length != 4) return null;
            var now = DateTimeOffset.Now;
            return subscription.CreateSnapshot(
                ReadQuota(labels[0], labels[1], subscription.First.WebShowsUsed, now),
                ReadQuota(labels[2], labels[3], subscription.Second.WebShowsUsed, now), now.ToUnixTimeSeconds());
        }

        internal static QuotaWindow ReadQuota(string value, string reset, bool used, DateTimeOffset now)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            var percentages = Percentage.Matches(value);
            if (percentages.Count > 1) return null;
            var numeric = percentages.Count == 0 ? value.Trim() : percentages[0].Groups[1].Value;
            double amount;
            if (!double.TryParse(numeric.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out amount) || amount < 0 || amount > 100) return null;
            return new QuotaWindow
            {
                Percent = used ? 100 - amount : amount,
                Reset = string.IsNullOrWhiteSpace(reset) ? null : OpenPanels.ParseReset(reset.Trim(), now, 366),
                Approximate = !string.IsNullOrEmpty(reset) && (reset.IndexOf("resets in", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    reset.Contains("후 초기화") || reset.Contains("후에 초기화"))
            };
        }

        internal static Task<string> Pick(CoreWebView2 core, Uri dashboard, string requestId)
        {
            var serializer = Json.Serializer();
            return core.ExecuteScriptAsync("(() => {" + PageFunctions + @"
                if (window.__usageWidgetPick) window.removeEventListener('click', window.__usageWidgetPick, true);
                if (!samePage(" + serializer.Serialize(dashboard.AbsoluteUri) + @")) return false;
                const selectorFor = (node) => {
                    const pieces = [];
                    while (node instanceof HTMLElement) {
                        const id = node.id;
                        if (/^[A-Za-z][A-Za-z0-9_-]{0,63}$/.test(id) && document.querySelectorAll('#' + CSS.escape(id)).length === 1) {
                            pieces.unshift('#' + CSS.escape(id));
                            break;
                        }
                        const name = CSS.escape(node.localName);
                        let order = 1;
                        for (let sibling = node.previousElementSibling; sibling; sibling = sibling.previousElementSibling)
                            if (sibling.localName === node.localName) order++;
                        pieces.unshift(name + ':nth-of-type(' + order + ')');
                        node = node.parentElement;
                    }
                    return pieces.join(' > ');
                };
                const pick = (event) => {
                    if (!event.isTrusted) return;
                    const node = event.target;
                    const text = visibleText(node);
                    const selector = text ? selectorFor(node) : null;
                    if (!selector || selector.length > 512) return;
                    event.preventDefault();
                    event.stopImmediatePropagation();
                    window.removeEventListener('click', pick, true);
                    window.__usageWidgetPick = null;
                    window.chrome.webview.postMessage({ kind: 'usageWidgetPick', request: " + serializer.Serialize(requestId) +
                    @", selector, text });
                };
                window.__usageWidgetPick = pick;
                window.addEventListener('click', pick, true);
                return true;
            })()");
        }

        internal static void CancelPick(CoreWebView2 core)
        {
            ObserveError(core.ExecuteScriptAsync(@"if(window.__usageWidgetPick) {
                window.removeEventListener('click', window.__usageWidgetPick, true); window.__usageWidgetPick = null;
            }"));
        }

        private static QuotaResult Failure(string detail)
        {
            return new QuotaResult { Status = detail };
        }
    }
}
