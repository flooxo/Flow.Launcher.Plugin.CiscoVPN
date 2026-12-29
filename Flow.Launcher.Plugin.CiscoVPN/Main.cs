using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;

namespace Flow.Launcher.Plugin.CiscoVPN
{
    public class CiscoVpnPlugin : IPlugin
    {
        private const string Icon = @"Images\cisco.png";

        private PluginInitContext context;
        private CiscoClient client;
        private int busy;

        public void Init(PluginInitContext context)
        {
            this.context = context;
            client = CiscoClient.Find();
        }

        public List<Result> Query(Query query)
        {
            client ??= CiscoClient.Find();
            if (client == null)
            {
                return new List<Result>
                {
                    new Result
                    {
                        Title = "Cisco VPN client not found",
                        SubTitle = "Install Cisco AnyConnect or Cisco Secure Client",
                        IcoPath = Icon
                    }
                };
            }

            var state = client.GetState();
            var isUp = state == CiscoClient.Connected;
            var status = (state ?? "unknown").ToLowerInvariant();
            var host = GetPreference("DefaultHostName");
            var target = host == null ? "" : $" to {host}";

            var results = new List<(string[] Commands, Result Result)>
            {
                (new[] { "connect", "up" }, new Result
                {
                    Title = "Cisco VPN connect",
                    SubTitle = isUp ? "Already connected" : $"Connect{target} (currently: {status})",
                    IcoPath = Icon,
                    Score = isUp ? 0 : 100,
                    Action = _ => isUp || Run(Connect)
                }),
                (new[] { "disconnect", "down" }, new Result
                {
                    Title = "Cisco VPN disconnect",
                    SubTitle = state == CiscoClient.Disconnected
                        ? "Already disconnected"
                        : $"Disconnect the tunnel (currently: {status})",
                    IcoPath = Icon,
                    Score = isUp ? 100 : 0,
                    Action = _ => state == CiscoClient.Disconnected || Run(Disconnect)
                })
            };

            if (host != null)
            {
                var isSaved = PasswordStore.Exists(host);
                results.Add((new[] { "login" }, new Result
                {
                    Title = isSaved ? "Cisco VPN login: replace saved password" : "Cisco VPN login: save password",
                    SubTitle = $"Keep the password for {host} in the Windows Credential Manager",
                    IcoPath = Icon,
                    Action = _ => Run(() => SavePassword(host))
                }));

                if (isSaved)
                {
                    results.Add((new[] { "logout" }, new Result
                    {
                        Title = "Cisco VPN logout: delete saved password",
                        SubTitle = $"Remove the password for {host} from the Windows Credential Manager",
                        IcoPath = Icon,
                        Action = _ => Run(() =>
                        {
                            PasswordStore.Delete(host);
                            return "Saved password deleted";
                        })
                    }));
                }
            }

            var search = query.Search.Trim();
            return results
                .Where(r => r.Commands.Any(c => c.StartsWith(search, StringComparison.OrdinalIgnoreCase)))
                .Select(r => r.Result)
                .ToList();
        }

        /// <summary>
        /// Runs an operation in the background, one at a time, and reports the outcome.
        /// </summary>
        private bool Run(Func<string> operation)
        {
            if (Interlocked.Exchange(ref busy, 1) == 1)
            {
                context.API.ShowMsg("Cisco VPN", "Another operation is still running", Icon);
                return true;
            }

            Task.Run(() =>
            {
                try
                {
                    context.API.ShowMsg("Cisco VPN", operation(), Icon);
                }
                catch (Exception e)
                {
                    context.API.ShowMsg("Cisco VPN failed", e.Message, Icon);
                }
                finally
                {
                    Interlocked.Exchange(ref busy, 0);
                }
            });
            return true;
        }

        /// <summary>
        /// Connects in the background with the saved password. Without one, the Cisco window opens and the
        /// user logs in as usual.
        /// </summary>
        private string Connect()
        {
            var host = GetPreference("DefaultHostName");
            if (host != null && PasswordStore.Exists(host))
            {
                try
                {
                    return ConnectWithPassword(host);
                }
                catch (Exception)
                {
                    client.ShowWindow();
                    throw;
                }
            }

            if (LoginWindow.Find() == null)
                client.PressConnect(TimeSpan.FromSeconds(20), inBackground: false);
            return client.WaitForState(CiscoClient.Connected, TimeSpan.FromMinutes(2))
                ? "Connected"
                : "Not connected yet. Check the Cisco window.";
        }

        private string ConnectWithPassword(string host)
        {
            // Disposing shows the login window if it is still open, whatever the reason.
            using var concealer = new LoginConcealer(host);
            if (LoginWindow.Find() == null)
                client.PressConnect(TimeSpan.FromSeconds(20), inBackground: true);

            // The password is only sent once, so a changed password can't lock the account.
            var sinceSubmit = new Stopwatch();
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < TimeSpan.FromMinutes(1))
            {
                if (client.GetState() == CiscoClient.Connected)
                {
                    concealer.ReturnToTray();
                    return "Connected";
                }

                var login = LoginWindow.Find();
                if (sinceSubmit.IsRunning)
                {
                    if (login != null && sinceSubmit.Elapsed > TimeSpan.FromSeconds(3))
                        throw new InvalidOperationException("Cisco asks for the login again. If your password changed, run 'cisco login'.");
                }
                else if (login != null)
                {
                    if (!login.IsFor(host))
                        throw new InvalidOperationException($"The login window is not for {host}, so the saved password was not used");

                    // A second prompt has to be visible.
                    concealer.Stop();
                    if (!login.Submit(PasswordStore.Read(host) ?? ""))
                        throw new InvalidOperationException("Password filled in. Complete the other fields in the Cisco window.");
                    sinceSubmit.Start();
                }
                else if (concealer.Elapsed > TimeSpan.FromSeconds(3))
                {
                    throw new InvalidOperationException("The login window looks different than expected. Log in there yourself.");
                }

                Thread.Sleep(150);
            }

            throw new TimeoutException("Not connected yet. Check the Cisco window.");
        }

        private string SavePassword(string host)
        {
            var entered = PasswordStore.Prompt(host, GetPreference("DefaultUser"));
            if (entered == null)
                return "Password not changed";
            if (entered.Value.Password.Length == 0)
                return "The password was empty and was not saved";

            PasswordStore.Save(host, entered.Value.User, entered.Value.Password);
            return $"Password for {host} saved";
        }

        private string Disconnect()
        {
            var output = client.Execute("disconnect", timeoutMs: 30000);
            if (!client.WaitForState(CiscoClient.Disconnected, TimeSpan.FromSeconds(10)))
                throw new InvalidOperationException($"Still connected. {output}".Trim());
            return "Disconnected";
        }

        /// <summary>
        /// Returns a value the Cisco client remembered from the last connection, or null.
        /// </summary>
        private string GetPreference(string name)
        {
            try
            {
                var preferences = XDocument.Load(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "Cisco", client.ProductName, "preferences.xml"));
                var value = preferences.Descendants(name).FirstOrDefault()?.Value.Trim();
                return string.IsNullOrEmpty(value) ? null : value;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
