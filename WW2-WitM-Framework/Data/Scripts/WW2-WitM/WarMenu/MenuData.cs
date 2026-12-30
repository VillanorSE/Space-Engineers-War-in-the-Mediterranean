using System.Collections.Generic;
using ProtoBuf;

namespace WW2WitM.WarMenu
{
    // What the Encounters mod (WW2-WitM-MES) hands the menu, as bytes. That mod has the same classes (MapServer.cs,
    // ContractsWindow.cs, WarScoreTab.cs, MenuLink.cs): only add members, with new numbers, and never change old ones, because
    // the two mods are published one after the other.

    // ---------------- the map ----------------

    [ProtoContract]
    public class MapMarker
    {
        [ProtoMember(1)] public string Name = "";
        // Port, Airfield, Depot, Installation, AirCore, NavalCore, StaticCore or GroundCore: the icon is WitM_Map{Kind}. Or Player: an arrow.
        [ProtoMember(2)] public string Kind = "";
        // "Gray", "Green", "" for neutral, "Own" for the viewer's faction's cores, or "Friend" for a Buddy Up ally's.
        [ProtoMember(3)] public string Side = "";
        [ProtoMember(4)] public double X;
        [ProtoMember(5)] public double Y;
        [ProtoMember(6)] public double Z;
        // Kind "Player" only: a point ahead of the player, for the way their arrow points.
        [ProtoMember(7)] public double AheadX;
        [ProtoMember(8)] public double AheadY;
        [ProtoMember(9)] public double AheadZ;
        // Cores from CoreMap only: the grid, so a map LCD can put its own craft where the screen is now.
        [ProtoMember(10)] public long Grid;
        // Kind "Player" only: of the viewer's own faction (their names go before allies').
        [ProtoMember(11)] public bool Mate;
    }

    // A territory zone: centre in world coordinates and the radius it has now.
    [ProtoContract]
    public class MapZone
    {
        [ProtoMember(1)] public bool Green;
        [ProtoMember(2)] public double X;
        [ProtoMember(3)] public double Y;
        [ProtoMember(4)] public double Z;
        [ProtoMember(5)] public double Radius;
    }

    // A circle of neutral Spain (Framework Data/Spain/SpainZone.txt): centre in world coordinates, radius in metres along the ground.
    [ProtoContract]
    public class MapCircle
    {
        [ProtoMember(1)] public bool Exclude;
        [ProtoMember(2)] public double X;
        [ProtoMember(3)] public double Y;
        [ProtoMember(4)] public double Z;
        [ProtoMember(5)] public double Radius;
    }

    [ProtoContract]
    public class MapPacket
    {
        [ProtoMember(1)] public List<MapMarker> Markers = new List<MapMarker>();
        // Answer to a map LCD (no installations).
        [ProtoMember(2)] public bool Lcd;
        [ProtoMember(3)] public List<MapZone> Zones = new List<MapZone>();
        [ProtoMember(4)] public List<MapCircle> Spain = new List<MapCircle>();
    }

    // ---------------- contracts ----------------

    [ProtoContract]
    public class ContractLine
    {
        [ProtoMember(1)] public int Order;        // 0 cargo, 1 recon, 2 bounty
        [ProtoMember(2)] public string Type = "";
        [ProtoMember(3)] public int Number;
        [ProtoMember(4)] public int Pay;
        [ProtoMember(5)] public int Km;
        [ProtoMember(6)] public string Time = "";
        [ProtoMember(7)] public string Job = "";
        [ProtoMember(8)] public string Full = "";   // the Contract block's text; "" from an older Encounters mod
    }

    [ProtoContract]
    public class ContractWindowData
    {
        [ProtoMember(1)] public List<ContractLine> Mine = new List<ContractLine>();
        [ProtoMember(2)] public List<ContractLine> Open = new List<ContractLine>();
        [ProtoMember(3)] public string Text = "";   // the same list as text, for a client that cannot open the window
        [ProtoMember(4)] public string SideNotice = "";   // why the war contracts are missing, for a player without a side
    }

    // ---------------- war score and news ----------------

    [ProtoContract]
    public class TabPerson
    {
        [ProtoMember(1)] public string Name = "";
        [ProtoMember(2)] public int Points;
    }

    // A player faction's players on one side; Name is empty for players without a faction.
    [ProtoContract]
    public class TabFaction
    {
        [ProtoMember(1)] public string Name = "";
        [ProtoMember(2)] public int Points;
        [ProtoMember(3)] public List<TabPerson> Members = new List<TabPerson>();
    }

    [ProtoContract]
    public class TabSide
    {
        [ProtoMember(1)] public string Side = "";
        [ProtoMember(2)] public int Points;
        [ProtoMember(3)] public int Players;
        [ProtoMember(4)] public List<TabFaction> Factions = new List<TabFaction>();
    }

    [ProtoContract]
    public class WarScoreTabData
    {
        [ProtoMember(1)] public List<TabSide> Sides = new List<TabSide>();
    }

    // One bulletin entry; stamp and text are formatted on the server.
    [ProtoContract]
    public class NewsItem
    {
        [ProtoMember(1)] public string Stamp = "";
        [ProtoMember(2)] public string Text = "";
        [ProtoMember(3)] public string Faction = "";
    }

    [ProtoContract]
    public class NewsFeed
    {
        [ProtoMember(1)] public List<NewsItem> Items = new List<NewsItem>();
    }
}
