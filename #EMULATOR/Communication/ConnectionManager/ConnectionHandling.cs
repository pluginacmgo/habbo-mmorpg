using System;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Fleck;
using Plus.Communication.ConnectionManager;
using Plus.Communication;
using Plus.Communication.WebSocket;
using log4net;

namespace Plus.Communication.ConnectionManager
{
    public class ConnectionHandling
    {
        private static readonly ILog log = LogManager.GetLogger("Plus.Communication.ConnectionManager");
        
        private readonly SocketManager manager;
        private WebSocketConnectionHandler webSocketHandler;
        private FlashRuffleSocketProxy ruffleSocketProxy;
        private readonly bool webSocketEnabled;

        public ConnectionHandling(int port, int maxConnections, int connectionsPerIP, bool enabeNagles, bool enableWebSocket = true)
        {
            manager = new SocketManager();
            manager.init(port, maxConnections, connectionsPerIP, new InitialPacketParser(), !enabeNagles);
            webSocketEnabled = enableWebSocket;
            
            if (webSocketEnabled)
            {
                // Initialize WebSocket on separate port
                // TCP: 30000, WebSocket: 2096 (Nitro standard port)
                int wsPort = 2096;
                webSocketHandler = new WebSocketConnectionHandler(wsPort, maxConnections, connectionsPerIP);
                ruffleSocketProxy = new FlashRuffleSocketProxy(30002, port);
                log.Info($"Dual-Protocol Mode: Flash TCP:{port} + Nitro WebSocket:{wsPort}");
            }
            else
            {
                log.Info("Single-Protocol Mode: Flash (TCP) only");
            }
        }

        public void init()
        {
            // Initialize TCP Socket for Flash
            manager.connectionEvent += manager_connectionEvent;
            manager.initializeConnectionRequests();
            
            // Initialize WebSocket for Nitro
            if (webSocketEnabled && webSocketHandler != null)
            {
                try
                {
                    webSocketHandler.Initialize();
                    ruffleSocketProxy.Start();
                }
                catch (Exception ex)
                {
                    log.Error($"Failed to initialize WebSocket: {ex.Message}");
                    log.Warn("Continuing with Flash-only mode");
                }
            }
        }

        private void manager_connectionEvent(ConnectionInformation connection)
        {
            connection.connectionChanged += connectionChanged;

            var game = PlusEnvironment.GetGame();
            if (game == null || game.GetClientManager() == null)
            {
                log.Error("A Flash connection arrived before the game client manager was ready.");
                connection.Dispose();
                return;
            }

            game.GetClientManager().CreateAndStartClient(
                Convert.ToInt32(connection.getConnectionID()),
                connection);
        }

        private void connectionChanged(ConnectionInformation information, ConnectionState state)
        {
            if (state == ConnectionState.CLOSED)
            {
                CloseConnection(information);
            }
        }

        private void CloseConnection(ConnectionInformation Connection)
        {
            try
            {
                Connection.Dispose();
                PlusEnvironment.GetGame().GetClientManager().DisposeConnection(Convert.ToInt32( Connection.getConnectionID()));
            }
            catch (Exception e)
            {
                Core.ExceptionLogger.LogException(e);
            }
        }

        public void Destroy()
        {
            manager.destroy();
            
            // Destroy WebSocket handler
            if (webSocketHandler != null)
            {
                webSocketHandler.Destroy();
            }

            ruffleSocketProxy?.Dispose();
        }
    }

    /// <summary>
    /// Bridges Ruffle's browser WebSocket to the emulator's legacy Flash TCP
    /// socket. Browsers cannot open the raw TCP socket required by this client.
    /// </summary>
    internal sealed class FlashRuffleSocketProxy : IDisposable
    {
        private static readonly ILog log = LogManager.GetLogger("Plus.Communication.RuffleProxy");
        private readonly int _proxyPort;
        private readonly int _gamePort;
        private readonly ConcurrentDictionary<IWebSocketConnection, TcpClient> _clients =
            new ConcurrentDictionary<IWebSocketConnection, TcpClient>();
        private Fleck.WebSocketServer _server;

        public FlashRuffleSocketProxy(int proxyPort, int gamePort)
        {
            _proxyPort = proxyPort;
            _gamePort = gamePort;
        }

        public void Start()
        {
            FleckLog.Level = LogLevel.Error;
            _server = new Fleck.WebSocketServer($"ws://0.0.0.0:{_proxyPort}");
            _server.Start(socket =>
            {
                var tcpClient = new TcpClient();
                try
                {
                    if (!tcpClient.ConnectAsync(IPAddress.Loopback, _gamePort).Wait(5000))
                    {
                        tcpClient.Dispose();
                        socket.Close();
                        return;
                    }

                    var stream = tcpClient.GetStream();
                    long browserBytes = 0;
                    long gameBytes = 0;
                    int browserFrames = 0;
                    int gameChunks = 0;
                    if (!_clients.TryAdd(socket, tcpClient))
                    {
                        tcpClient.Dispose();
                        socket.Close();
                        return;
                    }

                    socket.OnBinary = data =>
                    {
                        try
                        {
                            stream.Write(data, 0, data.Length);
                            Interlocked.Add(ref browserBytes, data.Length);
                            if (Interlocked.Increment(ref browserFrames) <= 5)
                                log.Info($"Ruffle -> Flash: binary frame ({data.Length} bytes)");
                        }
                        catch
                        {
                            CloseClient(socket);
                        }
                    };
                    socket.OnClose = () => CloseClient(socket);
                    socket.OnError = error =>
                    {
                        log.Warn($"Ruffle WebSocket proxy error: {error.Message}");
                        CloseClient(socket);
                    };

                    Task.Run(async () =>
                    {
                        var buffer = new byte[8192];
                        try
                        {
                            while (tcpClient.Connected && socket.IsAvailable)
                            {
                                int bytesRead = await stream.ReadAsync(buffer, 0, buffer.Length);
                                if (bytesRead == 0)
                                    break;

                                var packet = new byte[bytesRead];
                                Buffer.BlockCopy(buffer, 0, packet, 0, bytesRead);
                                socket.Send(packet);
                                Interlocked.Add(ref gameBytes, bytesRead);
                                if (Interlocked.Increment(ref gameChunks) <= 5)
                                    log.Info($"Flash -> Ruffle: TCP data ({bytesRead} bytes)");
                            }
                        }
                        catch (ObjectDisposedException)
                        {
                            // Expected when the browser closes the WebSocket.
                        }
                        catch (Exception ex)
                        {
                            log.Warn($"Ruffle TCP proxy read failed: {ex.Message}");
                        }
                        finally
                        {
                            log.Info($"Ruffle proxy closed; browser sent {browserBytes} bytes and game sent {gameBytes} bytes");
                            CloseClient(socket);
                        }
                    });

                    log.Info($"Ruffle WebSocket proxy connected to Flash TCP client on port {_gamePort}");
                }
                catch (Exception ex)
                {
                    tcpClient.Dispose();
                    log.Warn($"Could not connect Ruffle proxy to Flash TCP port {_gamePort}: {ex.Message}");
                    socket.Close();
                }
            });

            log.Info($"Ruffle WebSocket proxy started on port {_proxyPort}");
        }

        private void CloseClient(IWebSocketConnection socket)
        {
            if (_clients.TryRemove(socket, out var client))
            {
                try { client.Close(); }
                catch { }
                client.Dispose();
            }
        }

        public void Dispose()
        {
            foreach (var socket in _clients.Keys)
                CloseClient(socket);

            _server?.Dispose();
        }
    }
}
