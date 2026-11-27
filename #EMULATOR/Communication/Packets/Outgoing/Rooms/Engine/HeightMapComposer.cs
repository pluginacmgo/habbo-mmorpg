using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Plus.Communication.Packets.Outgoing.Rooms.Engine
{
    class HeightMapComposer : ServerPacket
    {
        public HeightMapComposer(string Map)
            : base(ServerPacketHeader.HeightMapMessageComposer)
        {
            Map = Map.Replace("\n", "");
            string[] Split = Map.Split('\r');
            int rowCount = Split.Length;
            if (rowCount > 0 && Split[rowCount - 1].Length == 0)
                rowCount--;

            int width = rowCount > 0 ? Split[0].Length : 0;
            base.WriteInteger(width);
            base.WriteInteger(rowCount * width);
            int x = 0;
            int y = 0;
            for (y = 0; y < rowCount; y++)
            {
                for (x = 0; x < width; x++)
                {
                    char pos;

                    try
                    {
                        pos = x < Split[y].Length ? Split[y][x] : 'x';
                    }
                    catch { pos = 'x'; }

                    if (pos == 'x')
                        base.WriteShort(-1);
                    else
                    {
                        int Height = 0;
                        if (int.TryParse(pos.ToString(), out Height))
                        {
                            Height = Height * 256;
                        }
                        else
                        {
                            Height = ((Convert.ToInt32(pos) - 87) * 256);
                        }
                        base.WriteShort(Height);
                    }
                }
            }
        }
    }
}
