// Ship gun spread: the Workshop's large grid guns scatter two to three times as wide at every target.
// Takes the definitions the gun packs send to WeaponCore, raises DeviateShotAngle and sends them on with a higher priority.
// Small grid versions of the same guns scatter wider at small grid targets only.
// The big guns' shells also get their arc and their look here (NavalShells.cs).
// Fletcher Armaments' 5-inch guns load the WitM Heavy Shell instead of that pack's own shells,
// and its 20 mm Oerlikons fire the WitM 20 mm rounds (WitM_Oerlikon.cs).
// Also: every gun that fires real ammunition draws a token 1 kW, enough to stop it on a grid without power.
// Yakobe's M1910 Maxim fires the WitM MG rounds (WitM_Maxim.cs).
// And Terran Titans' Mk 15 torpedo launchers fire the WitM torpedo (WitM_ShipTorpedo.cs).
using System;
using System.Collections.Generic;
using Sandbox.ModAPI;
using VRage.Game.Components;
using VRage.Utils;
using static Scripts.Structure;

namespace Scripts
{
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class SmallTargetSpread : MySessionComponentBase
    {
        private const long ToCore = 7771;
        private const long FromCore = 7772;

        // Spread = the pack's spread x this.
        private const float LightAA = 2f;
        private const float MediumAA = 3f;
        private const float DualPurpose = 2f;
        private const float MainGun = 3f;

        // The pack's magazine, and the WitM one its guns load instead. Rounds, damage and reload stay the pack's.
        private static readonly Dictionary<string, string> OurMagazine = new Dictionary<string, string>
        {
            { "5InchShell", "WitM_Ammo_Heavy" },
            { "FR_5InchShell", "WitM_Ammo_Heavy" },
        };

        private const float TokenPower = 0.001f; // MW; WeaponCore never goes lower

        private static readonly string[] LightParts =
        {
            "12.7mm DSHK_2BU",
            "13mm Quad Hotchkiss",
            "13mm Twin Hotchkiss",
            "20mm Oerlikon Dual",
            "20mm Oerlikon Single",
            "2Cm Flak 38",
            "2cm Flakvierling Remodel",
            "M2 Turret FA",
            "SC20-39 Automatic Turret",
        };

        private static readonly string[] MediumParts =
        {
            "1.1mm Chicago Piano",
            "1.1mm Chicago Piano G2",
            "1.1mm Chicago Piano G3",
            "1.1mm Chicago Piano G4",
            "Type96SingleMount",
            "37mm Flak",
            "37mm Flak Single",
            "37mm MLE 1933 Remodel",
            "37mm MLE 1935 ACAD Remodel",
            "37mm Quad 70k",
            "40mm Bofors Quad G2",
            "40mm Bofors Quad G3",
            "40mm Bofors Quad G4",
            "40mm Bofors Quad Remodel",
            "40mm Bofors Single",
            "40mm Bofors Twin",
            "40mm L/60 Bofors Quad",
            "7 Inch UP Rocket Launcher",
            "QF4 Pom Pom Remodel",
            "SC45-40 Automatic Turret",
        };

        private static readonly string[] DualParts =
        {
            "3 Inch 50 Mk 22",
            "57 mm/60 1950",
            "76.2mm 39K",
            "85mm 92K",
            "90 mm/50 OTO Model 1939",
            "90 mm/50 OTO Model 1939 Twin Mount",
            "10.7cm SK C33",
            "100mm/45 MLE 1931 Remodel",
            "100mm/45 MLE 1931 Twin Remodel",
            "12.7cm L45 Remodel",
            "12.8cm SK C34 Remodel",
            "12cm45TwinRNN",
            "4.5 Inch Mark 12 Remodel",
            "4.7 Inch Mark 12 Remodel",
            "5-Inch 54 Mark 16",
            "5-Inch MLE 1948",
            "5-Inch Mark 12",
            "5-Inch Mark 30 Remodel",
            "5-Inch54Twin",
        };

        private static readonly string[] MainParts =
        {
            "CA90-45 Coastal Turret",
            "138.6mm 40 MLE 1927 Remodel",
            "152mm MLE 1930",
            "152mm MLE 1930 RF Remodel",
            "152mm MLE 1930 Remodel",
            "152mm OTO Model 1936",
            "15Cm SKC28 Remodel",
            "15Cm SKC28 Remodel NRF",
            "15Cm Tbts KC36T Remodel",
            "15cm45 Casemate",
            "15cm55 Twin Casemate",
            "6 Inch 53 Mark 18 Twin",
            "6 Inch Dp Mark 16",
            "6 Inch Remodel",
            "6Inch50 Casemate",
            "6Inch53 Casemate",
            "20.3 cm 60 C34",
            "203mm 53 Model 1929",
            "203mm MLE 1931 Remodel",
            "203mm MLE 1931 Remodel RF",
            "8-Inch 50 BL",
            "8-Inch 55 MK 16",
            "8-Inch 55 MK 9",
            "12 Inch 35 Mark 3",
            "12 Inch 45 Mark X",
            "12 Inch Mark 5",
            "12 Inch Mark 7",
            "12 Inch Mark 8",
            "14 Inch MK 12",
            "254 mm/45 Bofors",
            "28 cm SK C/34 naval gun",
            "28 cm SK L/50 gun",
            "380mm/45 MLE 1935 Remodel",
            "381mm Dual Cannon",
            "381mm Dual Cannon Grey",
            "381mm Dual Cannon NR",
            "381mm Dual Cannon NR Grey",
            "CA250-35 Coastal Artillery Turret",
            "OTO 381mm",
            "16 Inch 45 Mark 1",
            "16 Inch 50 Mark 7",
            "16 Inch 50 Mark 7 NRF",
            "16 Inch Gun Mk8",
            "16 Inch Gun Redux",
            "16-inch Mark 6 gun",
            "18Inch48Triple",
            "420mm German Twin",
            "46 cm/45 Type 94 naval gun",
        };

        // Small grid blocks that share a gun's name.
        private static readonly HashSet<string> SmallBlocks = new HashSet<string>
        {
            "FL2cmSmall",
            "2cmFlakQuadSmall",
            "37mmFlakDualSmall",
            "37mmFlakSingleSmall",
            "BoforSingleRemodelSmall",
        };

        private readonly Dictionary<string, float> _factors = new Dictionary<string, float>();
        private readonly HashSet<string> _done = new HashSet<string>();
        private readonly Dictionary<byte[], byte[]> _sent = new Dictionary<byte[], byte[]>();
        private bool _sending;
        private int _power;
        private int _shells;
        private int _loads;

        public override void LoadData()
        {
            Add(LightParts, LightAA);
            Add(MediumParts, MediumAA);
            Add(DualParts, DualPurpose);
            Add(MainParts, MainGun);
            MyAPIGateway.Utilities.RegisterMessageHandler(ToCore, OnDefinitions);
            // Packs that loaded before this mod send again; WeaponCore ignores the repeats.
            MyAPIGateway.Utilities.SendModMessage(FromCore, null);
        }

        public override void BeforeStart()
        {
            _sent.Clear();
            MyLog.Default.WriteLine("WitM ship gun spread: set on " + _done.Count + " of " + _factors.Count + " guns");
            MyLog.Default.WriteLine("WitM gun power: 1 kW set on " + _power + " guns of other mods");
            MyLog.Default.WriteLine("WitM naval shells: arc and look set on " + _shells + " shells");
            MyLog.Default.WriteLine("WitM shells: loaded by " + _loads + " guns of other mods");
        }

        protected override void UnloadData()
        {
            MyAPIGateway.Utilities.UnregisterMessageHandler(ToCore, OnDefinitions);
            _sent.Clear();
        }

        private void Add(string[] parts, float factor)
        {
            foreach (var part in parts)
                _factors[part] = factor;
        }

        private static bool IsSmall(WeaponDefinition gun)
        {
            foreach (var mount in gun.Assignments.MountPoints)
                if (SmallBlocks.Contains(mount.SubtypeId))
                    return true;
            return false;
        }

        // Lasers, radars and other equipment without magazines keep their own draw.
        private static bool FiresRealAmmo(WeaponDefinition gun)
        {
            if (gun.HardPoint.HardWare.Type != WeaponDefinition.HardPointDef.HardwareDef.HardwareType.BlockWeapon || gun.Ammos == null)
                return false;
            var real = false;
            foreach (var ammo in gun.Ammos)
            {
                var magazine = !string.IsNullOrEmpty(ammo.AmmoMagazine) && ammo.AmmoMagazine != "Energy";
                if (ammo.HardPointUsable && (!magazine || ammo.HybridRound))
                    return false;
                real |= magazine; // four naval guns call their only shell not usable, and fire it
            }
            return real;
        }

        // Splinters too: WeaponCore lets a gun take every magazine named in its list.
        private static bool UseOurMagazine(WeaponDefinition gun)
        {
            var changed = false;
            if (gun.Ammos == null)
                return false;
            foreach (var ammo in gun.Ammos)
            {
                string ours;
                if (ammo.AmmoMagazine == null || !OurMagazine.TryGetValue(ammo.AmmoMagazine, out ours))
                    continue;
                ammo.AmmoMagazine = ours;
                changed = true;
            }
            return changed;
        }

        private void OnDefinitions(object message)
        {
            var data = message as byte[];
            if (_sending || data == null)
                return;

            byte[] changed;
            if (!_sent.TryGetValue(data, out changed))
            {
                changed = Change(data);
                _sent[data] = changed;
            }
            if (changed == null)
                return;

            _sending = true;
            try { MyAPIGateway.Utilities.SendModMessage(ToCore, changed); }
            finally { _sending = false; }
        }

        private byte[] Change(byte[] data)
        {
            try
            {
                var pack = MyAPIGateway.Utilities.SerializeFromBinary<ContainerDefinition>(data);
                if (pack?.WeaponDefs == null)
                    return null;

                var guns = new List<WeaponDefinition>();
                foreach (var gun in pack.WeaponDefs)
                {
                    var factor = 0f;
                    var spread = gun.HardPoint.PartName != null && gun.HardPoint.DeviateShotAngle > 0
                        && _factors.TryGetValue(gun.HardPoint.PartName, out factor);
                    var power = gun.HardPoint.HardWare.IdlePower > TokenPower && FiresRealAmmo(gun);
                    var tube = Parts.IsShipTube(gun.HardPoint.PartName);
                    OldAmmoSwap.Remember(gun);
                    var oerlikon = Parts.IsOerlikon(gun);
                    if (oerlikon)
                        Parts.ChangeOerlikon(gun);
                    var maxim = Parts.IsMaxim(gun);
                    if (maxim)
                        Parts.ChangeMaxim(gun);
                    var load = UseOurMagazine(gun) || oerlikon || maxim;
                    if (!spread && !power && !tube && !load)
                        continue;
                    if (load)
                        _loads++;
                    if (tube)
                        Parts.ChangeShipTube(gun, ModContext.ModPath);
                    if (spread)
                    {
                        if (IsSmall(gun))
                            gun.HardPoint.DeviateShotAngleSGModifier = gun.HardPoint.DeviateShotAngle * (factor - 1f);
                        else
                            gun.HardPoint.DeviateShotAngle *= factor;
                        _done.Add(gun.HardPoint.PartName);
                        var dual = Array.IndexOf(DualParts, gun.HardPoint.PartName) >= 0;
                        if (gun.Ammos != null && (dual || Array.IndexOf(MainParts, gun.HardPoint.PartName) >= 0))
                            _shells += NavalShells.Change(gun, dual);
                    }
                    if (power)
                    {
                        gun.HardPoint.HardWare.IdlePower = TokenPower;
                        _power++;
                    }
                    gun.HardPoint.DefinitionPriority++;
                    OldAmmoSwap.Remember(gun);
                    guns.Add(gun);
                }
                return guns.Count == 0 ? null : MyAPIGateway.Utilities.SerializeToBinary(new ContainerDefinition { WeaponDefs = guns.ToArray() });
            }
            catch (Exception e)
            {
                MyLog.Default.WriteLine("WitM ship gun spread: a gun pack was left unchanged: " + e);
                return null;
            }
        }
    }
}
