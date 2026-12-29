using Library;
using Server.Models;
using System;
using System.Linq;
using S = Library.Network.ServerPackets;

namespace Server.Envir.Commands.Command.Admin
{
    class AddStat : AbstractParameterizedCommand<IAdminCommand>
    {
        public override string VALUE => "ADDSTAT";
        public override int PARAMS_LENGTH => 4;

        public override void Action(PlayerObject player, string[] vals)
        {
            if (vals.Length < PARAMS_LENGTH)
                ThrowNewInvalidParametersException(); //AddStat Weapon MaxDC 50

            if (!Enum.TryParse(vals[1], true, out EquipmentSlot tslot))
                ThrowNewInvalidParametersException();
            if (!Enum.TryParse(vals[2], true, out Stat tstat))
                ThrowNewInvalidParametersException();
            if (!int.TryParse(vals[3], out int tamount))
                ThrowNewInvalidParametersException();

            if (player.Equipment[(int)tslot] != null)
            {
                bool takesOff = tamount < 0 && player.Equipment[(int)tslot].AddedStats.Any(s => s.Stat == tstat);
                Stat has = takesOff ? Stat.None : player.Equipment[(int)tslot].OtherWeaponElement(tstat);
                if (has != Stat.None)
                {
                    player.Connection.ReceiveChat($"A weapon has only one attack element; this one has {has}.", MessageType.System);
                    return;
                }

                player.Equipment[(int)tslot].AddStat(tstat, tamount, StatSource.Added);
                if (tamount > 0) player.Equipment[(int)tslot].MarkWeaponElement(tstat);
                player.Equipment[(int)tslot].StatsChanged();

                player.SendShapeUpdate();
                player.RefreshStats();

                player.Enqueue(new S.ItemStatsRefreshed { GridType = GridType.Equipment, Slot = (int)tslot, NewStats = player.Equipment[(int)tslot].ShownStats });
                player.Connection.ReceiveChat(string.Format("{0} added {1} + {2}", player.Equipment[(int)tslot].Info.ItemName, tstat, tamount), MessageType.System);
            }
        }
    }
}
