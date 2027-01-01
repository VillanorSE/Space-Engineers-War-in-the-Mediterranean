// Ship gun spread: the Workshop's large grid guns scatter two to three times as wide at every target.
// Takes the definitions the gun packs send to WeaponCore, raises DeviateShotAngle and sends them on with a higher priority.
// Small grid versions of the same guns scatter wider at small grid targets only.
// The big guns' shells also get their arc and their look here (NavalShells.cs), and guns up to 57 mm, two of 75 mm, four of 105 to 165 mm and the mortars their tracers and hits, the other tank guns their trails (PackTracers.cs).
// Also: every gun that fires real ammunition draws a token 1 kW, enough to stop it on a grid without power.
// Some guns of Fletcher and Terran Titans get a sound name of their own (Sounds), and those with several barrels one sound a salvo (Salvos).
// Consty's fixed 12.7 mm fires as our own does (WingGun). Yakobe's machine guns sound as ours of their ammo do, and Fletcher's twin Oerlikons as two guns (Loops). Fletcher's quad Hotchkiss has a firing loop, and the bullets of all his Hotchkiss drop (Hotchkiss).
// Tank guns of 60 mm and up have one sound for a shell flying past (PackHits.cs, TankGuns), and Yakobe's big HE rounds our explosions (Explosions).
// Fletcher Armaments' 5-inch guns load the WitM Heavy Shell instead of that pack's own shells,
// and its 20 mm Oerlikons fire the WitM 20 mm rounds (WitM_Oerlikon.cs).
// Yakobe's M1910 Maxim fires the WitM MG rounds (WitM_Maxim.cs).
// And Terran Titans' Mk 15 torpedo launchers fire the WitM torpedo (WitM_ShipTorpedo.cs).
// And every large-grid gun turret of every pack may target players: Characters is added to its threat list when the pack left it out.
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

        // Guns that share their firing sound with guns of another magazine. The Framework replaces a sound under its name,
        // for every gun that fires it, so these get names of their own. The sounds are in WW2-WitM-Framework.
        private static readonly Dictionary<string, string> Sounds = new Dictionary<string, string>
        {
            { "37mm MLE 1935 ACAD Remodel", "WitM_Mle1935_Fire" },
            { "37mm MLE 1933 Remodel", "WitM_FA37mmTwin_Fire" }, // our light shell sound
            { "90 mm/50 OTO Model 1939", "WitM_OTO90_Fire" }, // XtraSmallShot is also the 76 to 100 mm guns'
            { "90 mm/50 OTO Model 1939 Twin Mount", "WitM_FA90mmTwin_Fire" },
            { "76.2mm 39K", "WitM_FA76mmTwin_Fire" },
            { "3 Inch 50 Mk 22", "WitM_FA3inchTwin_Fire" },
            { "85mm 92K", "WitM_FA85mmTwin_Fire" },
            { "10.7cm SK C33", "WitM_FA105mmTwin_Fire" },
            { "4.5 Inch Mark 12 Remodel", "WitM_FA120mmTwin_Fire" }, // GenSmallShot is the 127 mm singles'
            { "4.7 Inch Mark 12 Remodel", "WitM_FA120mmTwin_Fire" },
            { "12cm45TwinRNN", "WitM_FA120mmTwin_Fire" },
            { "12.8cm SK C34 Remodel", "WitM_FA127mmTwin_Fire" },
            { "5-Inch Mark 12", "WitM_FA127mmTwin_Fire" }, // the twin Mark 32; the single Mark 12 has the same name and keeps GenSmallShot
            { "5-Inch54Twin", "WitM_FA127mmTwin_Fire" },
            { "5-Inch MLE 1948", "WitM_FA127mmTwin_Fire" },
            { "138.6mm 40 MLE 1927 Remodel", "WitM_FA138mm_Fire" },
            { "15cm45 Casemate", "WitM_FA15cm_Fire" },
            { "15cm55 Twin Casemate", "WitM_FA15cmTwin_Fire" },
            { "15Cm Tbts KC36T Remodel", "WitM_FA15cmTwin_Fire" }, // the twin; the single has the same name (Single15)
            { "15Cm SKC28 Remodel", "WitM_FA15cmPair_Fire" }, // its second barrel follows after 0.25 s
            { "15Cm SKC28 Remodel NRF", "WitM_FA15cmPair_Fire" },
            { "6Inch50 Casemate", "WitM_FA6inch_Fire" },
            { "6Inch53 Casemate", "WitM_FA6inch_Fire" },
            { "6 Inch Dp Mark 16", "WitM_FA6inchSalvo_Fire" },
            { "6 Inch 53 Mark 18 Twin", "WitM_FA6inchSalvo_Fire" },
            { "6 Inch Remodel", "WitM_FA6inchSalvo_Fire" },
            { "152mm MLE 1930", "WitM_FA152mmSalvo_Fire" },
            { "152mm MLE 1930 Remodel", "WitM_FA152mmSalvo_Fire" },
            { "152mm MLE 1930 RF Remodel", "WitM_FA152mmSalvo_Fire" },
            { "152mm OTO Model 1936", "WitM_FA152mmSalvo_Fire" },
            { "203mm 53 Model 1929", "WitM_FA203mmTwin_Fire" },
            { "20.3 cm 60 C34", "WitM_FA20cmPair_Fire" }, // their second barrels follow after 0.5 s
            { "203mm MLE 1931 Remodel", "WitM_FA203mmPair_Fire" },
            { "203mm MLE 1931 Remodel RF", "WitM_FA203mmPair_Fire" },
            { "254 mm/45 Bofors", "WitM_FA12inchTwin_Fire" }, // battleship twins: the second barrel follows after 0.17 to 0.3 s. The triples keep their mods' sounds
            { "12 Inch 35 Mark 3", "WitM_FA12inchTwin_Fire" },
            { "12 Inch 45 Mark X", "WitM_FA12inchTwin_Fire" },
            { "12 Inch Mark 5", "WitM_FA12inchTwin_Fire" },
            { "12 Inch Mark 7", "WitM_FA12inchTwin_Fire" },
            { "28 cm SK L/50 gun", "WitM_TT28cmTwin_Fire" },
            { "381mm Dual Cannon", "WitM_FA381mmTwin_Fire" },
            { "381mm Dual Cannon Grey", "WitM_FA381mmTwin_Fire" },
            { "381mm Dual Cannon NR", "WitM_FA381mmTwin_Fire" },
            { "381mm Dual Cannon NR Grey", "WitM_FA381mmTwin_Fire" },
            { "16 Inch Gun Mk8", "WitM_FA16inchTwin_Fire" },
            { "420mm German Twin", "WitM_FA420mmTwin_Fire" },
            { "380mm/45 MLE 1935 Remodel", "WitM_FA380mmQuad_Fire" },
            { "SC20-39 Automatic Turret", "WitM_20mm_Shot" }, // Yakobe's guns that played the game's own rifle or large calibre shot: our sounds of their ammo or size
            { "CC30-34 Tank Gun", "WitM_SA18_Shot" },
            { "SC105-34 Support Howitzer", "WitM_105mm_Fire" },
            { "RC60-43 Recoilless Rifle", "WitM_RC60_Fire" },
            { "SC47-15 Tank Gun", "WitM_SA18_Shot" }, // the pack's is all mechanism
            { "SC75-40 QF Support Gun", "WitM_SC75_Fire" }, // made from the pack's own
            { "SC175-54 Heavy Howitzer", "WitM_FA15cm_Fire" },
            { "L9A2 Demolition Howitzer", "WitM_FA15cm_Fire" }, // the pack's rang on for 7 s
            { "QF L1A1 120mm Gun", "AWGAnsaldoShot" }, // the sound of the other tank guns of 84 to 127 mm
            { "60mm HVMS Gun", "WitM_60mm_Fire" }, // a sound for each size (Mike Dude, 2027-01-01)
            { "CN105 F1 Tank Cannon", "WitM_105mmTank_Fire" },
            { "57 mm/60 1950", "WitM_FA57mmTwin_Fire" }, // AAGenericHeavyShot is the 40 mm Bofors'
        };
        private const string Twin15 = "WitM_FA15cmTwin_Fire";
        private const string Single15 = "WitM_FA15cm_Fire";

        // Sounds for all barrels of a mount, played once a salvo. Files picked at random, one a barrel, would jump in loudness.
        private static readonly HashSet<string> Salvos = new HashSet<string>
        {
            "WitM_FA37mmTwin_Fire",
            "WitM_FA3inchTwin_Fire",
            "WitM_FA76mmTwin_Fire",
            "WitM_FA85mmTwin_Fire",
            "WitM_FA90mmTwin_Fire",
            "WitM_FA105mmTwin_Fire",
            "WitM_FA120mmTwin_Fire",
            "WitM_FA127mmTwin_Fire",
            "WitM_FA15cmTwin_Fire",
            "WitM_FA15cmPair_Fire",
            "WitM_FA6inchSalvo_Fire",
            "WitM_FA152mmSalvo_Fire",
            "WitM_FA203mmTwin_Fire",
            "WitM_FA203mmPair_Fire",
            "WitM_FA20cmPair_Fire",
            "WitM_FA12inchTwin_Fire",
            "WitM_TT28cmTwin_Fire",
            "WitM_FA381mmTwin_Fire",
            "WitM_FA16inchTwin_Fire",
            "WitM_FA420mmTwin_Fire",
            "WitM_FA380mmQuad_Fire",
        };
        private const uint SalvoGap = 10; // ticks before the next salvo can come: the sound is stopped then
        // The 37 mm Mle 1933 and the 3"/50 fire 16 and 5 salvos from one magazine, 1.4 and 1.2 s apart: too soon to stop the sound in between. Their sound is a silent loop with the shot as its end:
        // WeaponCore starts the loop with each salvo and ends it 1 tick later, and the end rings out over the next salvo.
        private static readonly HashSet<string> Looped = new HashSet<string> { "WitM_FA37mmTwin_Fire", "WitM_FA3inchTwin_Fire" };

        // Consty's 12.7 mm fires 900 a minute and slows down when hot, which a firing loop can't follow. It gets the rate, heat and sound of our Fixed HMG (WitM_FixedHMG.cs).
        private const string WingGun = "50Cal";

        private static void AsOurHmg(WeaponDefinition gun)
        {
            gun.HardPoint.Ui.RateOfFire = false;
            gun.HardPoint.Loading.RateOfFire = 600;
            gun.HardPoint.Loading.HeatPerShot = 52;
            gun.HardPoint.Loading.MaxHeat = 3000;
            gun.HardPoint.Loading.Cooldown = 0.4f;
            gun.HardPoint.Loading.HeatSinkRate = 225;
            gun.HardPoint.Loading.DegradeRof = false;
            gun.HardPoint.Audio.FiringSound = "WitM_HMG_Loop";
            gun.HardPoint.Audio.FiringSoundPerShot = false;
            gun.HardPoint.Audio.FireSoundEndDelay = 0;
        }

        // Yakobe's machine guns: our 7.7 mm or 12.7 mm shots, in a loop at each gun's own rate. The loops are made for these rates (GUNS in design/gun-sounds/mg-loops/tools/build_loops.py in se-mod-production).
        private static readonly Dictionary<string, string> Loops = new Dictionary<string, string>
        {
            { "M1910 Maxim Machine Gun", "WitM_MG77Maxim_Loop" },
            { "MG6-35 Light Machine Gun", "WitM_MG635_Loop" },
            { "MG6-35 Light Machine Gun [Mounted]", "WitM_MG635_Loop" },
            { "MG6-35 Light Machine Gun [Ball Mounted]", "WitM_MG635_Loop" },
            { "MG14-56 Heavy Machine Gun", "WitM_MG1456_Loop" },
            // Fletcher's twins: with one sound a barrel, both started in the same tick and sounded hollow
            { "20mm Oerlikon Dual", "WitM_20mmTwin_Loop" },
            { "20mm Oerlikon Dual Small", "WitM_20mmTwin_Loop" },
        };

        private static void SoundAsOurs(WeaponDefinition gun, string loop)
        {
            gun.HardPoint.Ui.RateOfFire = false; // a loop can't follow the slider
            gun.HardPoint.Audio.FiringSound = loop;
            gun.HardPoint.Audio.FiringSoundPerShot = false;
            gun.HardPoint.Audio.FireSoundEndDelay = 0;
        }

        // The quad fires two barrels at a time. With one sound a barrel, both started in the same tick and combed. Now one loop holds both, 22 to 38 ms apart (design/gun-sounds/mg-loops in se-mod-production).
        private const string QuadHotchkiss = "13mm Quad Hotchkiss"; // the small grid's has more behind it
        private const string Hotchkiss = "Hotchkiss";

        // His anti-aircraft rounds fly dead straight. These drop as those of our own 12.7 mm do; WeaponCore aims for it.
        private static void ChangeHotchkiss(WeaponDefinition gun)
        {
            foreach (var ammo in gun.Ammos)
                ammo.Trajectory.GravityMultiplier = 1f;
            if (!gun.HardPoint.PartName.StartsWith(QuadHotchkiss))
                return;
            gun.HardPoint.Audio.FiringSound = "WitM_HMGQuad_Loop";
            gun.HardPoint.Audio.FiringSoundPerShot = false;
            gun.HardPoint.Audio.FireSoundEndDelay = 0;
        }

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
        private int _tracers;
        private int _loads;
        private int _players;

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
            MyLog.Default.WriteLine("WitM tracers: set on " + _tracers + " rounds of other mods");
            MyLog.Default.WriteLine("WitM shells: loaded by " + _loads + " guns of other mods");
            MyLog.Default.WriteLine("WitM player targeting: Characters added to " + _players + " turrets of other mods");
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

        // Barrels that fire one after the other, each shot a burst of its own to WeaponCore, may stop halfway, and the sound of the salvo would not play for the rest.
        // Without bursts, FireFull finishes the salvo. The time between the barrels stays as it was.
        // Bursts of more shots than a magazine holds, the 380 mm quad's two of two, are only a pause to WeaponCore: they stay, and FireFull finishes the salvo.
        private static void WholeSalvos(ref WeaponDefinition.HardPointDef.LoadingDef loading)
        {
            if (loading.BarrelsPerShot > 1 || loading.ShotsInBurst < 1)
                return;
            loading.FireFull = true;
            if (loading.ShotsInBurst > 1)
                return;
            if (loading.DelayAfterBurst * loading.RateOfFire > 3600)
                loading.RateOfFire = 3600 / loading.DelayAfterBurst;
            loading.ShotsInBurst = 0;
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

        // Gun turrets (not torpedo tubes, not small-grid-only) that track ships but not people get Characters,
        // so WeaponCore shows the Biologicals switch on them and NPC turrets can shoot players.
        private static bool AddCharacters(WeaponDefinition gun, bool tube)
        {
            var threats = gun.Targeting.Threats;
            if (tube || threats == null || !gun.HardPoint.Ai.TurretAttached)
                return false;
            if (gun.HardPoint.HardWare.Type != WeaponDefinition.HardPointDef.HardwareDef.HardwareType.BlockWeapon)
                return false;
            var grids = false;
            foreach (var threat in threats)
            {
                if (threat == WeaponDefinition.TargetingDef.Threat.Characters)
                    return false;
                grids |= threat == WeaponDefinition.TargetingDef.Threat.Grids;
            }
            if (!grids || IsSmallOnly(gun))
                return false;
            var more = new WeaponDefinition.TargetingDef.Threat[threats.Length + 1];
            for (var i = 0; i < threats.Length; i++)
                more[i] = threats[i];
            more[threats.Length] = WeaponDefinition.TargetingDef.Threat.Characters;
            gun.Targeting.Threats = more;
            return true;
        }

        private static bool IsSmallOnly(WeaponDefinition gun)
        {
            var mounts = gun.Assignments.MountPoints;
            if (mounts == null || mounts.Length == 0)
                return false;
            foreach (var mount in mounts)
                if (mount.SubtypeId != null && !SmallBlocks.Contains(mount.SubtypeId) && !mount.SubtypeId.EndsWith("Small"))
                    return false;
            return true;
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
                    var splinters = Parts.WitM_AmberSplinters(gun.Ammos);
                    var tracers = PackTracers.Change(gun);
                    var passing = PackHits.ChangePassing(gun);
                    var explosions = PackHits.ChangeExplosions(gun);
                    var size = 0;
                    var hits = gun.HardPoint.PartName != null && gun.Ammos != null && NavalShells.OnlyHits.TryGetValue(gun.HardPoint.PartName, out size);
                    string sound = null;
                    var named = gun.HardPoint.PartName != null && Sounds.TryGetValue(gun.HardPoint.PartName, out sound);
                    var salvo = named && Salvos.Contains(sound);
                    if (salvo && gun.HardPoint.Loading.MagsToLoad < 2) // a single: these guns load one shell a barrel
                    {
                        named = sound == Twin15;
                        sound = Single15;
                        salvo = false;
                    }
                    var wing = gun.HardPoint.PartName == WingGun;
                    string loop = null;
                    var looped = gun.HardPoint.PartName != null && Loops.TryGetValue(gun.HardPoint.PartName, out loop);
                    var hotchkiss = gun.HardPoint.PartName != null && gun.Ammos != null && gun.HardPoint.PartName.Contains(Hotchkiss);
                    // After the looks above: our rounds take the tracers that fit the gun's muzzle velocity from them, and keep their own hits.
                    var oerlikon = Parts.IsOerlikon(gun);
                    if (oerlikon)
                        Parts.ChangeOerlikon(gun);
                    var maxim = Parts.IsMaxim(gun);
                    if (maxim)
                        Parts.ChangeMaxim(gun);
                    var load = UseOurMagazine(gun) || oerlikon || maxim;
                    var players = AddCharacters(gun, tube);
                    if (players)
                        _players++;
                    if (!spread && !power && !tube && tracers == 0 && !splinters && !passing && !explosions && !named && !hits && !wing && !looped && !hotchkiss && !load && !players)
                        continue;
                    if (load)
                        _loads++;
                    if (wing)
                        AsOurHmg(gun);
                    if (looped)
                        SoundAsOurs(gun, loop);
                    if (hotchkiss)
                        ChangeHotchkiss(gun);
                    if (hits)
                        NavalShells.ChangeHits(gun, size);
                    if (named)
                        gun.HardPoint.Audio.FiringSound = sound;
                    if (salvo)
                    {
                        gun.HardPoint.Audio.FiringSoundPerShot = false;
                        if (Looped.Contains(sound))
                        {
                            gun.HardPoint.Audio.FireSoundEndDelay = 1;
                            gun.HardPoint.Audio.FireSoundNoBurst = false; // each of its salvos is a burst
                            gun.HardPoint.Loading.ShotsInBurst = 1;
                        }
                        else
                        {
                            WholeSalvos(ref gun.HardPoint.Loading);
                            gun.HardPoint.Audio.FireSoundEndDelay = (uint)gun.HardPoint.Loading.ReloadTime - SalvoGap;
                        }
                    }
                    _tracers += tracers;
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
