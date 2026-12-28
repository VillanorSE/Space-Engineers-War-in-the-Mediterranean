using System;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.ModAPI;

namespace WitM_CarrierElevator
{
    // Looks only, on each player's own PC: a landed plane fades out as it rolls on, instead of vanishing at once.
    // WeaponCore cannot fade a flying round's model, and the game's own fade leaves it standing where the round ended.
    // Any aircraft gets this if the model of its last landing stage is a file of this mod that ends in "_Landed.mwm". Only that
    // stage may use the file. The game calls each model as it moves, so nothing runs while no plane is on the deck.
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class LandedPlaneFade : MySessionComponentBase
    {
        public const int Ticks = 36; // how long the last landing stage takes

        const string LandedModel = "_Landed.mwm";

        bool _listening;

        public override void LoadData()
        {
            if (MyAPIGateway.Utilities.IsDedicated)
                return;
            MyAPIGateway.Entities.OnEntityAdd += OnEntityAdd;
            _listening = true;
        }

        protected override void UnloadData()
        {
            if (_listening)
                MyAPIGateway.Entities.OnEntityAdd -= OnEntityAdd;
            _listening = false;
        }

        void OnEntityAdd(IMyEntity entity)
        {
            var model = entity?.Model?.AssetName;
            if (model != null && model.EndsWith(LandedModel, StringComparison.OrdinalIgnoreCase)
                && model.StartsWith(ModContext.ModPath, StringComparison.OrdinalIgnoreCase))
                entity.PositionComp.OnPositionChanged += new Fade { Render = entity.Render }.Moved;
        }

        // One model. WeaponCore uses it again for a later plane.
        class Fade
        {
            public MyRenderComponentBase Render;

            int _start = -3 * Ticks;

            public void Moved(MyPositionComponentBase position)
            {
                var now = MyAPIGateway.Session.GameplayFrameCounter;
                if (now - _start > 2 * Ticks)
                    _start = now;
                Render.Transparency = Math.Min(1f, (now - _start) / (float)Ticks);
                Render.UpdateTransparency();
            }
        }
    }
}
