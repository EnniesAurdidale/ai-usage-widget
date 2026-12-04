using System;
using System.Diagnostics;
using System.IO;
using System.Threading;

namespace UsageWidget
{
    internal static class ServiceAccounts
    {
        internal const string CodexAccount = "codex-account";
        internal const string ClaudeAccount = "claude-account";
        internal const string AntigravityAccount = "antigravity-account";

        internal static readonly string[] Providers = { CodexAccount, ClaudeAccount, AntigravityAccount };
        internal static readonly string[] Names = { "Codex", "Claude", "Antigravity" };

        internal static bool IsSeparateAccount(string provider)
        {
            return provider == CodexAccount || provider == ClaudeAccount;
        }

        internal static string Name(string provider)
        {
            return Names[Array.IndexOf(Providers, provider)];
        }

        internal static CustomSubscription Create(string provider, string id, string nickname)
        {
            return new CustomSubscription
            {
                Id = id, Name = nickname, Source = provider,
                First = new CustomQuota { Name = "5시간" },
                Second = new CustomQuota { Name = "주간" }
            };
        }

        internal static QuotaResult Query(CustomSubscription account, CancellationToken stop)
        {
            var home = ProfilePath(account.Id);
            return account.Source == CodexAccount ? Codex.Query(stop, home) : ClaudeLive.QueryLinked(home, stop);
        }

        internal static ProcessStartInfo Login(string provider, string id)
        {
            string executable, arguments, variable = null;
            var folder = Storage.DirectoryPath;
            switch (provider)
            {
                case CodexAccount:
                    executable = Codex.Locate();
                    arguments = Codex.ProfileArguments + "login";
                    variable = Codex.ProfileVariable;
                    break;
                case ClaudeAccount:
                    executable = FindExecutable("claude.exe", Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".local", "bin", "claude.exe"));
                    arguments = "auth login --claudeai";
                    variable = ClaudeLive.ProfileVariable;
                    break;
                default:
                    executable = AntigravityLive.Locate(LiveBindings.Load());
                    arguments = "";
                    folder = Path.Combine(folder, "antigravity-signin");
                    break;
            }
            if (executable == null) return null;
            if (variable != null) folder = ProfilePath(id);
            Directory.CreateDirectory(folder);
            var start = new ProcessStartInfo(executable, arguments)
            {
                WorkingDirectory = folder,
                UseShellExecute = false
            };
            if (variable != null) start.EnvironmentVariables[variable] = folder;
            return start;
        }

        internal static string FindExecutable(string name, string preferred)
        {
            if (File.Exists(preferred)) return preferred;
            foreach (var entry in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';'))
            {
                var folder = entry.Trim().Trim('"');
                if (!Path.IsPathRooted(folder)) continue;
                var path = Path.Combine(folder, name);
                if (File.Exists(path)) return path;
            }
            return null;
        }

        private static string ProfilePath(string id)
        {
            Guid profileId;
            if (!Guid.TryParseExact(id, "N", out profileId)) throw new ArgumentException("계정 프로필을 확인해 주세요.");
            return Path.Combine(Storage.DirectoryPath, "linked-accounts", profileId.ToString("N"));
        }
    }
}
