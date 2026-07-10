using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using BombRushMP.Common;
using BombRushMP.Common.Networking;
using BombRushMP.Common.Packets;
using BombRushMP.NetworkInterfaceProvider;
using System.Numerics;
using System.Diagnostics;
using System.IO;

namespace CLIAcn
{
    class Program
    {
        private static INetClient _client;
        private static ushort _localId = 0;
        private static string _username = "";
        private static string _authKey = "";
        private static int _stageId = 0;
        private static bool _running = true;
        private static string _serverChallenge = "";
        private static bool _chatConsoleOpened = false;
        private static string _chatLogPath = "";
        private static Process _chatConsoleProcess = null;
        private static bool _inLobbyMenu = false;
        private static string _hwid = "";
        private static string _guid = "";
        private static Dictionary<ushort, ClientState> _clientStates = new Dictionary<ushort, ClientState>();

        static async Task Main(string[] args)
        {
            DisplayBanner();

            Console.Write("Enter The Server Address: ");
            string serverAddress = Console.ReadLine();
            if (serverAddress != null) serverAddress = serverAddress.Trim();
            else serverAddress = "";
            
            if (serverAddress.ToLower().Contains("free.soulisall.city"))
            {
                Console.WriteLine("Connection to this server is blocked.");
                return;
            }
            
            Console.Write("Enter The Server's Port: ");
            string portInput = Console.ReadLine();
            if (portInput != null) portInput = portInput.Trim();
            else portInput = "";
            int port = int.TryParse(portInput, out int p) ? p : 41585;

            Console.Write("Enter Your HWID (leave blank if none): ");
            _hwid = Console.ReadLine();
            if (_hwid != null) _hwid = _hwid.Trim();
            else _hwid = "";

            Console.Write("Enter Your GUID (leave blank if none): ");
            _guid = Console.ReadLine();
            if (_guid != null) _guid = _guid.Trim();
            else _guid = "";

            Console.Write("Enter A Username: ");
            _username = Console.ReadLine();
            if (_username != null) _username = _username.Trim();
            else _username = "Player";
            
            Console.Write("Enter An Auth Key (leave blank if none): ");
            _authKey = Console.ReadLine();
            if (_authKey != null) _authKey = _authKey.Trim();
            else _authKey = "";
            
            Console.Write("Enter A Stage ID: ");
            string stageInput = Console.ReadLine();
            if (stageInput != null) stageInput = stageInput.Trim();
            else stageInput = "";
            _stageId = int.TryParse(stageInput, out int s) ? s : 0;
            
            if (string.IsNullOrEmpty(serverAddress))
            {
                Console.WriteLine("Server address is required!");
                return;
            }

            NetworkingEnvironment.NetworkingInterface = NetworkInterfaceFactory.GetNetworkInterface(NetworkInterfaces.LiteNetLib);
            NetworkingEnvironment.UseNativeSocketsIfAvailable = true;
            NetworkingEnvironment.LogEventHandler += (log) => Console.WriteLine($"[Network] {log}");
            
            PacketFactory.Initialize();
            
            _client = NetworkingEnvironment.NetworkingInterface.CreateClient();
            _client.Connected += OnConnected;
            _client.MessageReceived += OnMessage;
            _client.Disconnected += OnDisconnected;
            _client.ConnectionFailed += OnConnectionFailed;
            
            Console.WriteLine($"Connecting to {serverAddress}:{port}...");
            
            if (!_client.Connect(serverAddress, port))
            {
                Console.WriteLine("Failed to initiate connection");
                return;
            }
            
            Console.WriteLine("Type messages to chat, or 'quit' to exit");
            
            await RunMainLoop();
        }

        private static async Task RunMainLoop()
        {
            while (_running)
            {
                _client?.Update();

                if (Console.KeyAvailable)
                {
                    string input = Console.ReadLine();
                    if (input != null && input.ToLower() == "quit")
                    {
                        _running = false;
                        break;
                    }

                    if (_inLobbyMenu)
                    {
                        HandleLobbyMenuInput(input);
                        continue;
                    }
                    else if (!string.IsNullOrEmpty(input) && _localId != 0)
                    {
                        SendChat(input);
                    }
                }

                await Task.Delay(16);
            }
            
            _client?.Disconnect();
            Console.WriteLine("Disconnected");
            
            if (_chatConsoleProcess != null && !_chatConsoleProcess.HasExited)
            {
                _chatConsoleProcess.Kill();
            }
        }

        private static void OnConnected(object sender, EventArgs e)
        {
            Console.WriteLine("Connected to server!");
            OpenChatConsole();
        }

        private static void OnDisconnected(object sender, DisconnectedEventArgs e)
        {
            Console.WriteLine($"Disconnected: {e.Reason}");
            _running = false;
        }

        private static void OnConnectionFailed(object sender, ConnectionFailedEventArgs e)
        {
            Console.WriteLine($"Connection failed: {e.Reason}");
            _running = false;
        }

        private static void OnMessage(object sender, MessageReceivedEventArgs e)
        {
            var packetId = (Packets)e.MessageId;
            
            try
            {
                var packet = PacketFactory.PacketFromMessage(packetId, e.Message);
                
                switch (packetId)
                {
                    case Packets.ServerChallenge:
                        var challenge = (ServerChallenge)packet;
                        _serverChallenge = challenge.Challenge;
                        Console.WriteLine("Received server challenge, sending authentication");
                        SendClientStateAndAuth();
                        break;
                        
                    case Packets.ServerConnectionResponse:
                        var response = (ServerConnectionResponse)packet;
                        _localId = response.LocalClientId;
                        Console.WriteLine($"Received local ID: {_localId}");
                        ShowLobbyMenu();
                        break;

                    case Packets.ServerChat:
                        var chat = (ServerChat)packet;
                        Console.WriteLine($"[{chat.Author}] {chat.Message}");
                        WriteToChatConsole($"[{chat.Author}] {chat.Message}");
                        break;
                        
                    case Packets.ServerClientStates:
                        var clientStates = (ServerClientStates)packet;
                        foreach (var clientState in clientStates.ClientStates)
                        {
                            _clientStates[clientState.Key] = clientState.Value;
                        }
                        Console.WriteLine("Received client states update");
                        break;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Error handling packet {packetId}: {ex.Message}");
            }
        }

        private static void SendClientStateAndAuth()
        {
            var clientState = new ClientState();
            clientState.Name = _username;
            clientState.CrewName = "";
            clientState.Stage = _stageId;
            clientState.Character = 0;
            clientState.FallbackCharacter = 0;
            clientState.FallbackOutfit = 0;
            clientState.Outfit = 0;
            clientState.SpecialSkin = SpecialSkins.None;
            clientState.SpecialSkinVariant = -1;
            clientState.HasSpecialUnlock = false;
            clientState.AllowTeleports = true;
            clientState.ShowBadges = true;
            clientState.User = new AuthUser();

            var hashedAuthKey = AuthUser.HashPassword(_authKey, _serverChallenge);
            var auth = new ClientAuth(hashedAuthKey, clientState, _hwid, _guid);
            var authMessage = PacketFactory.MessageFromPacket(auth, IMessage.SendModes.Reliable, NetChannels.Default);
            _client?.Send(authMessage);

            var visualState = new ClientVisualState();
            visualState.CurrentAnimation = 1252092624;
            visualState.Position = new Vector3(2.7161f, -0.91f, -2.046f);
            visualState.Rotation = Quaternion.CreateFromYawPitchRoll((float)(279.1345 * Math.PI / 180.0), 0f, 0f);
            var visualMessage = PacketFactory.MessageFromPacket(visualState, IMessage.SendModes.Reliable, NetChannels.Default);
            _client?.Send(visualMessage);
        }

        private static void SendChat(string message)
        {
            var chat = new ClientChat(message);
            var packet = PacketFactory.MessageFromPacket(chat, IMessage.SendModes.Reliable, NetChannels.Chat);
            _client?.Send(packet);
        }

        private static void OpenChatConsole()
        {
            if (_chatConsoleOpened)
                return;

            _chatConsoleOpened = true;
            _chatLogPath = Path.Combine(Path.GetTempPath(), $"chat_log_{Guid.NewGuid()}.txt");
            
            File.WriteAllText(_chatLogPath, "=== Chat Messages ===\n");
            
            try
            {
                _chatConsoleProcess = new Process();
                _chatConsoleProcess.StartInfo.FileName = "cmd.exe";
                _chatConsoleProcess.StartInfo.Arguments = $"/c title Chat Console && type \"{_chatLogPath}\" && echo Waiting for new messages... && powershell -Command \"Get-Content '{_chatLogPath}' -Wait -Tail 0\"";
                _chatConsoleProcess.StartInfo.UseShellExecute = true;
                _chatConsoleProcess.StartInfo.CreateNoWindow = false;
                _chatConsoleProcess.Start();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to open chat console: {ex.Message}");
                _chatConsoleOpened = false;
            }
        }

        private static void WriteToChatConsole(string message)
        {
            if (!_chatConsoleOpened || string.IsNullOrEmpty(_chatLogPath))
                return;

            try
            {
                File.AppendAllText(_chatLogPath, message + Environment.NewLine);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Failed to write to chat log: {ex.Message}");
            }
        }

        private static void ShowLobbyMenu()
        {
            _inLobbyMenu = true;
            Console.WriteLine("\n=== Lobby Options ===");
            Console.WriteLine("1: Send Chat Message");
            Console.WriteLine("2: List All Players In Stage");
            Console.WriteLine("Enter your choice (1 or 2):");
        }

        private static void HandleLobbyMenuInput(string input)
        {
            if (string.IsNullOrEmpty(input))
                return;

            switch (input.Trim())
            {
                case "1":
                    HandleSendChat();
                    break;
                case "2":
                    ListPlayersInStage();
                    break;
                default:
                    Console.WriteLine("Invalid choice. Please enter 1 or 2.");
                    ShowLobbyMenu();
                    break;
            }
        }

        private static void HandleSendChat()
        {
            Console.Write("Enter your message: ");
            string message = Console.ReadLine();

            if (!string.IsNullOrEmpty(message) && _localId != 0)
            {
                SendChat(message);
                Console.WriteLine("Message sent!");
            }
            else
            {
                Console.WriteLine("Message not sent (empty or not authenticated).");
            }

            ShowLobbyMenu();
        }

        private static void ListPlayersInStage()
        {
            Console.WriteLine("\n=== Players In Stage ===");
            
            if (_clientStates.Count == 0)
            {
                Console.WriteLine("No players in stage.");
            }
            else
            {
                foreach (var clientState in _clientStates)
                {
                    var player = clientState.Value;
                    Console.WriteLine($"ID: {clientState.Key} | Name: {player.Name} | Stage: {player.Stage} | Crew: {player.CrewName}");
                }
            }
            
            ShowLobbyMenu();
        }

        private static void DisplayBanner()
        {
            string bannerText = @"   █████████     █████████  ██████   █████              █████████  █████       █████
  ███░░░░░███   ███░░░░░███░░██████ ░░███              ███░░░░░███░░███       ░░███ 
 ░███    ░███  ███     ░░░  ░███░███ ░███             ███     ░░░  ░███        ░███ 
 ░███████████ ░███          ░███░░███░███  ██████████░███          ░███        ░███ 
 ░███░░░░░███ ░███          ░███ ░░██████ ░░░░░░░░░░ ░███          ░███        ░███ 
 ░███    ░███ ░░███     ███ ░███  ░░█████            ░░███     ███ ░███      █ ░███ 
 █████   █████ ░░█████████  █████  ░░█████            ░░█████████  ███████████ █████
░░░░░   ░░░░░   ░░░░░░░░░  ░░░░░    ░░░░░              ░░░░░░░░░  ░░░░░░░░░░░ ░░░░░ 
                                                                                   
                                                                                   
                                                                                   
";

            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine(bannerText);
            Console.ResetColor();
        }
    }
}
