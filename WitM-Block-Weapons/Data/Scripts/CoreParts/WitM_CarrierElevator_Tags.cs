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
                // Not while they take off or land: fighters dived on planes that low as if they were strafing the ship.
                ProjectileAmmoNames = new[] { Re2001.Airborne, V156.Airborne },
            },
        };
    }
}
