using Library;
using Library.SystemModels;
using Server.DBModels;
using Server.Envir;
using Server.Models.Monsters;
using System;
using System.Collections.Generic;
using System.Linq;
using S = Library.Network.ServerPackets;

namespace Server.Models
{
    public sealed class ConquestWar
    {
        public DateTime StartTime, EndTime;
        public CastleInfo Castle;

        public List<GuildInfo> Participants;
        public Map Map;

        public CastleObject CastleTarget;
        public bool Ended;

        public Dictionary<CharacterInfo, UserConquestStats> Stats = new Dictionary<CharacterInfo, UserConquestStats>();

        public void StartWar()
        {
            foreach (SConnection con in SEnvir.Connections)
                con.ReceiveChat(string.Format(con.Language.ConquestStarted, Castle.Name), MessageType.System);


            Map = SEnvir.GetMap(Castle.Map);

            // Each step on its own: one that fails must not leave the registrations gone and the NPCs hidden without a war that ends.
            SEnvir.Guard("conquest: hide NPCs", () => ShowNPCs(false));

            foreach (GuildInfo guild in Participants)
                guild.Conquest?.Delete();

            SEnvir.Broadcast(new S.GuildConquestStarted { Index = Castle.Index });

            PingPlayers();

            SEnvir.Guard("conquest: castle target", SpawnBoss);

            SEnvir.ConquestWars.Add(this);
        }

        private void ShowNPCs(bool visible)
        {
            for (int i = Map.NPCs.Count - 1; i >= 0; i--)
            {
                NPCObject npc = Map.NPCs[i];
                if (!Castle.ObjectiveRegion.PointList.Contains(npc.CurrentLocation)) continue;

                npc.Visible = visible;
                if (visible) npc.AddAllObjects();
                else npc.RemoveAllObjects();
            }
        }

        public void Process()
        {
            if (SEnvir.Now < EndTime) return;

            EndWar();
        }


        public void EndWar()
        {
            foreach (SConnection con in SEnvir.Connections)
                con.ReceiveChat(string.Format(con.Language.ConquestFinished, Castle.Name), MessageType.System);

            Ended = true;

            // Whatever fails, the war is over: left in the list it would end again every second.
            SEnvir.Guard("conquest: show NPCs", () => ShowNPCs(true));

            PingPlayers();

            SEnvir.Guard("conquest: remove castle target", DespawnBoss);

            SEnvir.ConquestWars.Remove(this);

            SEnvir.Guard("conquest: tell the result", TellResult);
        }

        private void TellResult()
        {
            SEnvir.Broadcast(new S.GuildConquestFinished { Index = Castle.Index });

            GuildInfo ownerGuild = SEnvir.GuildInfoList.Binding.FirstOrDefault(x => x.Castle == Castle);

            if (ownerGuild != null)
            {
                foreach (SConnection con in SEnvir.Connections)
                    con.ReceiveChat(string.Format(con.Language.ConquestOwner, ownerGuild.GuildName, Castle.Name), MessageType.System);

                UserConquest conquest = SEnvir.UserConquestList.Binding.FirstOrDefault(x => x.Castle == Castle && x.Castle == ownerGuild?.Castle);

                TimeSpan warTime = TimeSpan.MinValue;

                if (conquest != null)
                    warTime = (conquest.WarDate + conquest.Castle.StartTime) - SEnvir.Now;

                foreach (GuildMemberInfo member in ownerGuild.Members)
                {
                    if (member.Account.Connection?.Player == null) continue; //Offline

                    member.Account.Connection.Enqueue(new S.GuildConquestDate { Index = Castle.Index, WarTime = warTime, ObserverPacket = false });
                }
            }

            foreach (GuildInfo participant in Participants)
            {
                if (participant == ownerGuild) continue;

                foreach (GuildMemberInfo member in participant.Members)
                {
                    if (member.Account.Connection?.Player == null) continue; //Offline

                    member.Account.Connection.Enqueue(new S.GuildConquestDate { Index = Castle.Index, WarTime = TimeSpan.MinValue, ObserverPacket = false });
                }
            }
        }

        public void PingPlayers()
        {
            if (Map?.Players == null) return;

            foreach (PlayerObject player in Map.Players.ToList()) // the start may be on another map: they leave the list on the way
            {
                //if (!Castle.CastleRegion.PointList.Contains(player.CurrentLocation)) continue;

                if (player.Character.Account.GuildMember?.Guild?.Castle == Castle) continue;

                SEnvir.Guard("conquest: move players", () => player.Teleport(Castle.AttackSpawnRegion, null, 0));
            }
        }

        public void DespawnBoss()
        {
            if (CastleTarget == null) return;

            CastleObject target = CastleTarget;
            CastleTarget = null;
            target.EXPOwner = null;
            target.War = null;
            if (target.Node == null) return; // it never got onto the map
            target.Die();
            if (target.Node != null) target.Despawn();
        }
        public void SpawnBoss()
        {
            if (Castle.Monster != null)
            {
                switch (Castle.Monster.AI)
                {
                    case 1000: //CastleLord
                        CastleTarget = new CastleLord
                        {
                            MonsterInfo = Castle.Monster,
                            War = this,
                            Castle = Castle
                        };

                        CastleTarget.Spawn(Castle.ObjectiveRegion, null, 0);
                        break;
                    case 1001: //CastleFlag
                        CastleTarget = new CastleFlag
                        {
                            MonsterInfo = Castle.Monster,
                            War = this,
                            Castle = Castle
                        };

                        CastleTarget.Spawn(Castle.ObjectiveRegion, null, 0);
                        break;
                }
            }
        }

        public UserConquestStats GetStat(CharacterInfo character)
        {
            UserConquestStats user;

            if (!Stats.TryGetValue(character, out user))
            {
                user = SEnvir.UserConquestStatsList.CreateNewObject();

                user.Character = character;

                user.WarStartDate = StartTime;
                user.CastleName = Castle.Name;

                user.GuildName = character.Account.GuildMember?.Guild.GuildName ?? "No Guild.";
                user.CharacterName = character.CharacterName;
                user.Class = character.Class;
                user.Level = character.Level;

                Stats[character] = user;
            }

            return user;
        }
    }

}
