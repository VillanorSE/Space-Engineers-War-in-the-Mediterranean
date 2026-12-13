using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace WW2WitM.Supply
{
    // TEST ONLY: this whole file, the two lines in RefreshSession.HandleCommand and the "TestSet" trigger, action and command in
    // Triggers-ConvoyRaid.sbc come out before the Workshop upload (the commit "TEST ONLY: revert before Workshop upload").
    // Admin-only, through /witm (HandleCommand checks Admin/Owner):
    //   /witm testraid              the nearest cargo ship's escort timer is set to 29 minutes: the sure wave comes at the next escort minute.
    //   /witm testbounty [key]      moves your accepted bounty's spot onto you so its target spawns now (paid as usual); with no accepted
    //                               bounty it spawns the target (default AB41) 300-600 m from you, without a contract (no pay, /score points only).
    public partial class CargoContracts
    {
        private const string TestRaidCode = "WW2_TestRaid_Set", TestRaidProfile = "WW2-TestRaid-Command";

        public static string TestCommand(string[] words, IMyPlayer admin)
        {
            var character = admin != null ? admin.Character : null;
            if (character == null)
                return "Test commands need you to be in the world (not in the menu).";
            var here = character.GetPosition();
            if (words[1].Equals("testraid", StringComparison.OrdinalIgnoreCase))
                return TestRaid(here);
            return TestBounty(words, admin, here);
        }

        private static string TestRaid(Vector3D here)
        {
            var mes = SupplySession.Mes();
            if (mes == null || !mes.Ready)
                return "MES is not ready.";
            var found = new HashSet<IMyEntity>();
            MyAPIGateway.Entities.GetEntities(found, e => e is IMyCubeGrid);
            IMyCubeGrid best = null;
            double bestSq = 0;
            foreach (var e in found)
            {
                var grid = (IMyCubeGrid)e;
                var group = SupplySites.SpawnGroupOf(grid);
                if (grid.MarkedForClose || group == null || !group.StartsWith("WW2-CargoShip-", StringComparison.Ordinal))
                    continue;
                double sq = Vector3D.DistanceSquared(grid.GetPosition(), here);
                if (best == null || sq < bestSq)
                {
                    best = grid;
                    bestSq = sq;
                }
            }
            if (best == null)
                return "No cargo ship is spawned.";
            var blocks = new List<IMySlimBlock>();
            best.GetBlocks(blocks, b => b.FatBlock is IMyRemoteControl);
            if (blocks.Count == 0)
                return "The nearest cargo ship has no Remote Control.";
            mes.SendBehaviorCommand(new List<string> { TestRaidProfile }, blocks[0].FatBlock.GetPosition(), TestRaidCode, 150, 0);
            return SupplySites.SpawnGroupOf(best) + " is " + (int)Math.Sqrt(bestSq) + " m away. Its escort timer is set to 29 minutes:"
                + " stay within 1 km (reputation 500 or more with its enemy side) and the wave comes at the next escort minute, within 1-2 minutes.";
        }

        private static string TestBounty(string[] words, IMyPlayer admin, Vector3D here)
        {
            if (instance == null)
                return "Bounties are not running.";
            foreach (var b in State.Bounties)
                if (b.Player == admin.IdentityId && !b.Spawned)
                {
                    SetSpot(b, here);
                    instance.dirty = true;
                    return "Bounty " + b.Number + ": its spot is now where you stand. The target spawns within a minute, 100-400 m from you (ships need"
                        + " deep water there; planes spawn 700 m up). Disable it as normal and the bounty pays.";
                }
            string key = words.Length > 2 ? words[2] : "AB41";
            BountyTarget target = null;
            foreach (var t in BountyTarget.All)
                if (t.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                    target = t;
            if (target == null)
            {
                var keys = new List<string>();
                foreach (var t in BountyTarget.All)
                    keys.Add(t.Key);
                return "No bounty target '" + key + "'. Keys: " + string.Join(", ", keys.ToArray());
            }
            double height = target.Domain == BountyDomain.Air ? 700 : target.Domain == BountyDomain.Ground ? 2 : 0;
            if (Spawn(target.Group, here, 300, 600, height, target.Domain == BountyDomain.Sea) == 0)
                return "No room for " + target.Name + " here (ships need deep water, ground units dry land).";
            return target.Name + " spawned 300-600 m from you. You hold no accepted bounty, so it pays no bounty (accept one first to test the pay).";
        }
    }
}
