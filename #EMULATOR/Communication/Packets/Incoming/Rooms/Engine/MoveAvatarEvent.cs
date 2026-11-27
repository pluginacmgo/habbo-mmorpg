using System;
using System.Linq;
using System.Text;
using System.Collections.Generic;
using log4net;

using Plus.HabboHotel.Rooms;

namespace Plus.Communication.Packets.Incoming.Rooms.Engine
{
    class MoveAvatarEvent : IPacketEvent
    {
        private static readonly ILog log = LogManager.GetLogger("Plus.Communication.Packets.Incoming.Rooms.Engine.MoveAvatarEvent");

        public void Parse(HabboHotel.GameClients.GameClient Session, ClientPacket Packet)
        {
            if (Session == null || Session.GetHabbo() == null)
                return;

            if (!Session.GetHabbo().InRoom)
            {
                log.Warn($"Flash client {Session.ConnectionID}: move request ignored because the user is not in a room.");
                return;
            }

            Room Room = Session.GetHabbo().CurrentRoom;
            if (Room == null)
            {
                log.Warn($"Flash client {Session.ConnectionID}: move request ignored because the current room is missing.");
                return;
            }

            RoomUser User = Room.GetRoomUserManager().GetRoomUserByHabbo(Session.GetHabbo().Id);
            if (User == null)
            {
                log.Warn($"Flash client {Session.ConnectionID}: move request ignored because the room user is missing.");
                return;
            }

            if (!User.CanWalk)
            {
                log.Warn($"Flash client {Session.ConnectionID}: move request ignored because CanWalk is false.");
                return;
            }

            int MoveX = Packet.PopInt();
            int MoveY = Packet.PopInt();

            log.Info($"Flash client {Session.ConnectionID}: move request from ({User.X}, {User.Y}) to ({MoveX}, {MoveY}) in room {Room.Id}.");

            if (MoveX == User.X && MoveY == User.Y)
                return;

            if (User.RidingHorse)
            {
                RoomUser Horse = Room.GetRoomUserManager().GetRoomUserByVirtualId(User.HorseID);
                if (Horse != null)
                    Horse.MoveTo(MoveX, MoveY);
            }

            User.MoveTo(MoveX, MoveY);        
            log.Info($"Flash client {Session.ConnectionID}: move queued at ({User.X}, {User.Y}), goal ({User.GoalX}, {User.GoalY}), pathRecalc={User.PathRecalcNeeded}, roomTask={(Room.ProcessTask == null ? "null" : Room.ProcessTask.Status.ToString())}, crashed={Room.isCrashed}.");
        }
    }
}
