using static Scripts.Structure;

namespace Scripts
{
    partial class Parts
    {
        // Marks our planes, so elevators and their planes hunt each other's planes and leave missiles alone.
        const string PlaneTag = "WitM_CarrierElevator:Plane";

        private ProjectileTagDefinition PlaneTags => new ProjectileTagDefinition
        {
            Namespace = new ProjectileTagDefinition.Tag { ID = "WitM_CarrierElevator", PublicName = "Carrier Elevator" },
            DefinitionPriority = 0,
            Tags = new[] { new ProjectileTagDefinition.Tag { ID = "Plane", PublicName = "Carrier Aircraft" } },
        };

        private ProjectileTagAssignment[] PlaneTagAssignments => new[]
        {
            new ProjectileTagAssignment
            {
                Tag = PlaneTag,
                ProjectileAmmoNames = new[]
                {
                    "Re.2001 Fighter", "Re.2001 Fighter Airborne",
                    "Re.2001 Landing Test", "Re.2001 Landing Test Airborne", LandingRound,
                },
            },
        };
    }
}
