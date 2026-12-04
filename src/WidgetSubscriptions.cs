using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace UsageWidget
{
    internal sealed partial class Widget
    {
        private List<CustomSubscription> subscriptions = new List<CustomSubscription>();
        private readonly Dictionary<string, string> subscriptionDetails = new Dictionary<string, string>();
        private bool subscriptionLoadError;
        private bool subscriptionsNeedRefresh;

        private void ReadSubscriptions()
        {
            try { subscriptions = CustomSubscription.Load(); }
            catch (IOException) { subscriptionLoadError = true; }
            catch (UnauthorizedAccessException) { subscriptionLoadError = true; }
            catch (ArgumentException) { subscriptionLoadError = true; }
            catch (InvalidOperationException) { subscriptionLoadError = true; }
        }

        private bool EditSubscription(IWin32Window owner, CustomSubscription original)
        {
            using (var editor = new SubscriptionEditor(original))
            {
                if (editor.ShowDialog(owner) != DialogResult.OK) return false;
                var updated = editor.Subscription;
                if (!UpsertSubscription(owner, original, updated, null)) return false;
                if (updated.Automatic)
                {
                    if (querying) subscriptionsNeedRefresh = true;
                    else RefreshUsage();
                }
                return true;
            }
        }

        private bool UpsertSubscription(IWin32Window owner, CustomSubscription original,
            CustomSubscription updated, string detail)
        {
            var next = new List<CustomSubscription>(subscriptions);
            if (original == null) next.Add(updated);
            else next[next.IndexOf(original)] = updated;
            if (!SaveSubscriptions(next, owner)) return false;
            if (detail == null) subscriptionDetails.Remove(updated.Id);
            else subscriptionDetails[updated.Id] = detail;
            RebuildRows();
            return true;
        }

        private bool RemoveSubscription(IWin32Window owner, CustomSubscription subscription)
        {
            if (MessageBox.Show(owner, subscription.Name + " 구독을 위젯에서 삭제할까요?", "구독 삭제",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return false;
            var next = subscriptions.Where(item => item != subscription).ToList();
            if (!SaveSubscriptions(next, owner)) return false;
            subscriptionDetails.Remove(subscription.Id);
            RebuildRows();
            return true;
        }

        private bool SaveSubscriptions(List<CustomSubscription> next, IWin32Window owner)
        {
            try
            {
                CustomSubscription.Save(next);
                subscriptions = next;
                return true;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (InvalidOperationException) { }
            if (owner != null)
                MessageBox.Show(owner, "구독 설정을 저장하지 못했습니다.", "계정 및 연결",
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return false;
        }

        private async Task RefreshSubscriptions(CancellationToken token)
        {
            var current = subscriptions.Where(entry => entry.Automatic).ToArray();
            if (current.Length == 0) return;
            var results = new QuotaResult[current.Length];
            using (var browserSlots = new SemaphoreSlim(2))
            {
                var work = new List<Task>
                {
                    Task.Run(() => Parallel.For(0, current.Length, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
                    {
                        if (!token.IsCancellationRequested && !current[i].WebAccount) results[i] = current[i].Query(token);
                    }))
                };
                for (var i = 0; i < current.Length; i++)
                    if (current[i].WebAccount) work.Add(ReadWebSubscription(current[i], i, results, browserSlots, token));
                await Task.WhenAll(work);
            }
            if (closing) return;

            var updated = new List<CustomSubscription>();
            for (var i = 0; i < current.Length; i++)
            {
                var entry = current[i];
                var result = results[i];
                if (result == null || !subscriptions.Contains(entry)) continue;
                if (result.Status == null) subscriptionDetails.Remove(entry.Id);
                else subscriptionDetails[entry.Id] = result.Status;
                if (result.Snapshot == null) continue;
                entry.LastSnapshot = result.Snapshot;
                updated.Add(entry);
            }
            if (updated.Count != 0 && !SaveSubscriptions(subscriptions, null))
                foreach (var entry in updated)
                    subscriptionDetails[entry.Id] = "마지막 조회 결과를 저장하지 못했습니다.";
            RebuildRows();
        }

        private static async Task ReadWebSubscription(CustomSubscription entry, int index, QuotaResult[] results,
            SemaphoreSlim browserSlots, CancellationToken token)
        {
            await browserSlots.WaitAsync(token);
            try { results[index] = await WebDashboard.Query(entry, token); }
            finally { browserSlots.Release(); }
        }

        private void AddSubscriptionRows(List<DisplayRow> list)
        {
            foreach (var entry in subscriptions)
            {
                string detail;
                subscriptionDetails.TryGetValue(entry.Id, out detail);
                var start = list.Count;
                AddRows(list, entry.LastSnapshot, entry.Name, detail == null ? "갱신 대기" : "조회 확인 필요", detail);
                for (var i = start; i < list.Count; i++)
                {
                    var item = list[i];
                    item.DisplayName = entry.Name;
                    item.MeterSource = "subscription:" + entry.Id;
                    item.FirstCaption = entry.First.Name;
                    item.SecondCaption = entry.Second.Name;
                    item.Custom = true;
                }
            }
        }
    }
}
