using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Qqtang.Core.Tests
{
    /// <summary>The Go server of this repo, built from server/, on free ports, with its settings, database and log in a temporary folder.</summary>
    internal sealed class LiveServer : IDisposable
    {
        public static readonly string RepoRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

        public string Folder { get; } = Path.Combine(Path.GetTempPath(), "qqtang-unity-e2e-" + Guid.NewGuid().ToString("N").Substring(0, 8));
        /// <summary>Leave the folder with the log and the records there, to look into a failure.</summary>
        public bool KeepFolder { get; set; } = Environment.GetEnvironmentVariable("QQT_KEEP_TEST_FOLDER") != null;
        public string LogPath => Path.Combine(Folder, "server.jsonl");
        public string DataRoot { get; private set; }
        public int GamePort { get; private set; }
        public int ShopPort { get; private set; }
        public Process Process { get; private set; }

        /// <param name="accounts">1000001 and up, password 123456.</param>
        /// <returns>Null when this PC has no data for the server.</returns>
        public static async Task<LiveServer> StartAsync(int accounts, uint points, bool judgedRounds)
        {
            var server = new LiveServer();
            Directory.CreateDirectory(server.Folder);
            try
            {
                if (!server.FindData()) { server.Dispose(); return null; }
                await server.RunAsync(accounts, points, judgedRounds);
                return server;
            }
            catch
            {
                server.Dispose();
                throw;
            }
        }

        /// <summary>The original client's data, else what tools/make-standin-client.py puts together from local copies.</summary>
        private bool FindData()
        {
            // Not just the folder: links in it may lead to files that are gone.
            DataRoot = new[] { Path.Combine(RepoRoot, "local-runtime", "legacy-client"), Program.ResolveOriginalClientRoot() }
                .FirstOrDefault(root => File.Exists(Path.Combine(root, "map", "mapDesc.py")));
            if (DataRoot != null) return true;
            DataRoot = Path.Combine(Folder, "client");
            string error = Run("python", $"\"{Path.Combine(RepoRoot, "tools", "make-standin-client.py")}\" \"{DataRoot}\"", RepoRoot);
            if (error != null) Console.WriteLine("[INFO] " + error.Trim());
            return error == null;
        }

        /// <summary>Null when it went well, else what it had to say.</summary>
        private static string Run(string program, string arguments, string folder)
        {
            try
            {
                using var process = Process.Start(new ProcessStartInfo
                {
                    FileName = program, Arguments = arguments, WorkingDirectory = folder,
                    RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false
                });
                var output = process.StandardOutput.ReadToEndAsync();
                string error = process.StandardError.ReadToEnd();
                process.WaitForExit();
                return process.ExitCode == 0 ? null : $"{program} failed: {error}{output.Result}";
            }
            catch (System.ComponentModel.Win32Exception e)
            {
                return $"{program} cannot be started: {e.Message}";
            }
        }

        private async Task RunAsync(int accounts, uint points, bool judgedRounds)
        {
            string serverDir = Path.Combine(RepoRoot, "server");
            string exe = Path.Combine(Folder, "qqt-server.exe");
            string buildError = Run("go", $"build -o \"{exe}\" ./cmd/qqt-server", serverDir);
            if (buildError != null)
            {
                // The server module may pin a newer Go toolchain than the one installed offline.
                string prebuilt = Path.Combine(RepoRoot, "local-runtime", "qqt-server.exe");
                if (!File.Exists(prebuilt)) throw new Exception("no prebuilt local-runtime/qqt-server.exe either: " + buildError);
                File.Copy(prebuilt, exe, true);
                Console.WriteLine("[INFO] using the prebuilt local-runtime/qqt-server.exe, which may be older than server/: " + buildError.Split('\n')[0].Trim());
            }

            GamePort = FindFreePort();
            ShopPort = FindFreePort();
            string InServer(params string[] path) => Path.Combine(path.Prepend(serverDir).ToArray());
            object Account(int i) => i switch
            {
                0 => new { uin = 1000001, nickname = "PlayerOne", gender = 1 },
                1 => new { uin = 1000002, nickname = "PlayerTwo", gender = 0, identity = 0 },
                _ => new { uin = 1000001 + i, nickname = "Player" + (i + 1), gender = i % 2 }
            };
            object Item(int id, int quantity) => new { id, quantity };
            var settings = new
            {
                capture_root = Path.Combine(Folder, "captures"),
                log_file = LogPath,
                client_root = DataRoot,
                competitive_map_rules_path = InServer("data", "qqt_competitive_map_rules.json"),
                database_path = Path.Combine(Folder, "test.sqlite"),
                seed_uin = 1000001,
                initial_accounts = Enumerable.Range(0, accounts).Select(Account),
                adventure_rules_path = InServer("configs", "adventure-rules.json"),
                role_rules_path = InServer("configs", "role-rules.json"),
                equipment_seeds_path = InServer("configs", "starter-loadouts.json"),
                combine_recipes_path = InServer("data", "qqt_combine_recipes.json"),
                break_egg_rewards_path = InServer("configs", "break-egg-rewards.json"),
                forge_rules_path = InServer("data", "qqt_forge_rules.json"),
                item_image_aliases_path = InServer("configs", "item-image-aliases.json"),
                gm_http_address = "127.0.0.1:" + FindFreePort(),
                judged_rounds = judgedRounds ? new { enabled = true, record_path = "records" } : null, // off = not in the file at all
                directory_hall = new
                {
                    server_ip = "127.0.0.1", server_port = GamePort, server_udp_port = GamePort,
                    shop_server_id = 2, shop_server_port = ShopPort, shop_server_udp_port = ShopPort
                },
                max_packet_bytes = 1048576,
                idle_timeout_ms = 60000,
                player_profile = new
                {
                    nickname = "PlayerOne", gender = 1, icon_id = 0, player_id = 1, identity = 8192, section_id = 1, room_count = 100,
                    minimum_room_id = 1, tutorial_completed = true,
                    game_info = new { wins = 10, losses = 2, draws = 1, points, money = 99999, degree = 5, role_id = 1 },
                    inventory = new[] { Item(99, 1), Item(30098, 1), Item(9001, 1), Item(9011, 1), Item(2235, 2), Item(9020, 2), Item(9021, 2) }
                },
                listeners = new object[]
                {
                    new
                    {
                        name = "game-tcp", network = "tcp", address = "127.0.0.1:" + GamePort,
                        response = new
                        {
                            qqt_directory_response = true, qqt_login_success = true, qqt_room_list = true, qqt_player_list = true,
                            qqt_create_room_success = true, qqt_start_game_success = true, qqt_game_begin = true, qqt_game_event_relay = true
                        }
                    },
                    new
                    {
                        name = "shop-service", network = "tcp", address = "127.0.0.1:" + ShopPort,
                        response = new { qqt_login_success = true, qqt_shop_catalog = true, qqt_shop_type2_session = true }
                    },
                    new { name = "game-udp", network = "udp", address = "127.0.0.1:" + GamePort, response = new { } }
                }
            };
            string settingsPath = Path.Combine(Folder, "config.json");
            var omitNull = new JsonSerializerOptions { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
            File.WriteAllText(settingsPath, JsonSerializer.Serialize(settings, omitNull), new UTF8Encoding(false));

            Process = Process.Start(new ProcessStartInfo
            {
                FileName = exe, Arguments = $"-config \"{settingsPath}\"", WorkingDirectory = Folder,
                RedirectStandardError = true, RedirectStandardOutput = true, UseShellExecute = false
            });
            var errors = new StringBuilder();
            Process.OutputDataReceived += (_, e) => { };
            Process.ErrorDataReceived += (_, e) => { if (e.Data != null) errors.AppendLine(e.Data); };
            Process.BeginOutputReadLine();
            Process.BeginErrorReadLine();
            for (int i = 0; i < 40; i++)
            {
                if (Process.HasExited) throw new Exception("qqt-server exited early: " + errors);
                try
                {
                    using var probe = new TcpClient();
                    await probe.ConnectAsync("127.0.0.1", GamePort);
                    return;
                }
                catch (SocketException) { await Task.Delay(150); }
            }
            throw new Exception("Timed out waiting for qqt-server to listen");
        }

        // Test runs side by side look in different places: between finding a port and the server taking it lies some time.
        private static int _lastPort = 28000 + Environment.ProcessId / 4 % 300 * 20;

        private static int FindFreePort()
        {
            for (int i = 0; i < 500; i++)
            {
                int port = Interlocked.Increment(ref _lastPort);
                try
                {
                    var tcp = new TcpListener(IPAddress.Loopback, port);
                    tcp.Start();
                    tcp.Stop();
                    using var udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, port));
                    return port;
                }
                catch (SocketException) { }
            }
            throw new InvalidOperationException("Could not find a free TCP+UDP port.");
        }

        public void Dispose()
        {
            try
            {
                if (Process != null && !Process.HasExited)
                {
                    Process.Kill(true);
                    Process.WaitForExit(5000);
                }
            }
            catch (InvalidOperationException) { }
            if (KeepFolder) { Console.WriteLine("[INFO] kept " + Folder); return; }
            try { Directory.Delete(Folder, true); }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
        }
    }
}
