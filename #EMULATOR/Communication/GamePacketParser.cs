using System;
using System.IO;
using log4net;
using Plus.Communication.Packets.Incoming;
using Plus.Communication.ConnectionManager;
using Plus.HabboHotel.GameClients;
using Plus.Utilities;

namespace Plus.Communication
{
    public class GamePacketParser : IDataParser
    {
        private static readonly ILog log = LogManager.GetLogger("Plus.Messages.Net.GamePacketParser");

        public delegate void HandlePacket(ClientPacket message);

        private readonly GameClient currentClient;
        private ConnectionInformation con;

        private byte[] _pendingData = new byte[0];
        private int _loggedPackets;

        public GamePacketParser(GameClient me)
        {
            currentClient = me;
        }

        public void handlePacketData(byte[] Data)
        {
            try
            {
                if (Data == null || Data.Length == 0)
                    return;

                if (this.currentClient.RC4Client != null)
                {
                    this.currentClient.RC4Client.Decrypt(ref Data);
                }

                byte[] combined = new byte[this._pendingData.Length + Data.Length];
                Buffer.BlockCopy(this._pendingData, 0, combined, 0, this._pendingData.Length);
                Buffer.BlockCopy(Data, 0, combined, this._pendingData.Length, Data.Length);

                int offset = 0;
                while (combined.Length - offset >= 4)
                {
                    int msgLen = HabboEncoding.DecodeInt32(new byte[]
                    {
                        combined[offset], combined[offset + 1], combined[offset + 2], combined[offset + 3]
                    });
                    if (msgLen < 2 || msgLen > 5120)
                    {
                        log.Warn($"Flash client {currentClient.ConnectionID}: invalid incoming packet length {msgLen}; buffered {combined.Length - offset} bytes.");
                        this._pendingData = new byte[0];
                        return;
                    }

                    if (combined.Length - offset - 4 < msgLen)
                        break;

                    int header = HabboEncoding.DecodeInt16(new byte[]
                    {
                        combined[offset + 4], combined[offset + 5]
                    });
                    byte[] content = new byte[msgLen - 2];
                    Buffer.BlockCopy(combined, offset + 6, content, 0, content.Length);

                    if (_loggedPackets++ < 200)
                        log.Info($"Flash client {currentClient.ConnectionID}: received packet header {header} ({content.Length} bytes).");

                    ClientPacket message = new ClientPacket(header, content);
                    onNewPacket?.Invoke(message);
                    offset += 4 + msgLen;
                }

                int remaining = combined.Length - offset;
                this._pendingData = new byte[remaining];
                if (remaining > 0)
                    Buffer.BlockCopy(combined, offset, this._pendingData, 0, remaining);
            }
            catch (Exception e)
            {
                log.Error($"Flash client {currentClient.ConnectionID}: packet parsing failed.", e);
            }
        }

        public void Dispose()
        {
            onNewPacket = null;
            GC.SuppressFinalize(this);
        }

        public object Clone()
        {
            return new GamePacketParser(currentClient);
        }

        public event HandlePacket onNewPacket;

        public void SetConnection(ConnectionInformation con)
        {
            this.con = con;
            onNewPacket = null;
        }
    }
}
