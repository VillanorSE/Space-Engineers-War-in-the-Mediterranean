using System;
using Sandbox.ModAPI;
using VRage.Game;
using VRage.Game.Components;
using VRage.ModAPI;

namespace WitM_CarrierElevator
{
    // Looks only, on each player's own PC: a landed plane fades out instead of vanishing at once.
    // WeaponCore cannot fade a flying round's model, but the game can, if the model is told to before it is removed.
    // Any aircraft gets this if the model of its last landing stage is a file of this mod that ends in "_Stopped.mwm".
    // WeaponCore makes its models once, as the world loads, and uses them again, so nothing runs while planes fly.
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class LandedPlaneFade : MySessionComponentBase
    {
        const string LandedModel = "_Stopped.mwm";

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
                entity.Render.FadeOut = true;
        }
    }
}
