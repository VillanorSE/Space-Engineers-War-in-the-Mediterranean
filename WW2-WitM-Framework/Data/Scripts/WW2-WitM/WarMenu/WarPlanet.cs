using System;
using System.Collections.Generic;
using Sandbox.Game.Entities;
using Sandbox.ModAPI;
using VRage.ModAPI;
using VRageMath;

namespace WW2WitM.WarMenu
{
    // The Mediterranean, told from any other planet by its generator. A world may hold other planets, ours anywhere, or several
    // of ours: the map is of the one nearest to the player, and a position that lies nearer to another planet is not on it.
    public static class WarPlanet
    {
        // WW2-WitM-Planet, Data/PlanetGeneratorDefinitions.sbc.
        private const string Generator = "WW2WitM_Mediterranean";
        public const string Missing = "No map: this world does not have the WitM planet (WW2-WitM-Planet).";
        private const double LookSeconds = 2;
        // The scenario's planet sits at the world's centre, and the Encounters mod's places count from there.
        private const double OriginMetres = 1000;

        private static readonly List<MyPlanet> planets = new List<MyPlanet>();
        private static MyPlanet ours;
        private static DateTime looked = DateTime.MinValue;

        public static bool Here { get; private set; }
        public static bool AtOrigin { get; private set; }
        public static Vector3D Centre { get; private set; }

        public static void Reset()
        {
            planets.Clear();
            ours = null;
            looked = DateTime.MinValue;
            Here = AtOrigin = false;
            Centre = Vector3D.Zero;
        }

        // Finds the planet; at most every LookSeconds unless `now`. A joined player may get it after the world has loaded, and
        // an admin can add or delete one.
        public static void Look(bool now)
        {
            if (!now && (DateTime.UtcNow - looked).TotalSeconds < LookSeconds)
                return;
            looked = DateTime.UtcNow;
            planets.Clear();
            MyAPIGateway.Entities.GetEntities(null, Collect);
            var player = MyAPIGateway.Session.Player;
            var from = player != null ? player.GetPosition() : Vector3D.Zero;
            ours = null;
            double nearest = double.MaxValue;
            foreach (var p in planets)
            {
                double distance = Height(p, from);
                if (p.Generator == null || p.Generator.Id.SubtypeName != Generator || distance >= nearest)
                    continue;
                ours = p;
                nearest = distance;
            }
            Here = ours != null;
            Centre = Here ? ours.PositionComp.WorldAABB.Center : Vector3D.Zero;
            AtOrigin = Centre.Length() < OriginMetres;
            if (AtOrigin)
                Centre = Vector3D.Zero;
        }

        private static bool Collect(IMyEntity e)
        {
            var planet = e as MyPlanet;
            if (planet != null && !planet.MarkedForClose)
                planets.Add(planet);
            return false;
        }

        private static double Height(MyPlanet planet, Vector3D position)
        {
            return Vector3D.Distance(planet.PositionComp.WorldAABB.Center, position) - planet.AverageRadius;
        }

        // Is this position on our planet (or nearer to it than to any other)?
        public static bool Holds(Vector3D position)
        {
            if (ours == null)
                return false;
            double mine = Height(ours, position);
            foreach (var p in planets)
                if (p != ours && Height(p, position) < mine)
                    return false;
            return true;
        }

        // The Encounters mod's places fit only a planet at the world's centre.
        public static bool Shows(MapMarker marker)
        {
            return marker.Side == "Own" || marker.Side == "Friend" ? Holds(new Vector3D(marker.X, marker.Y, marker.Z)) : AtOrigin;
        }
    }
}
