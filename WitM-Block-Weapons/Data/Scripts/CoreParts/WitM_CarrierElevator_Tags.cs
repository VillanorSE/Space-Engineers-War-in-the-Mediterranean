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
                    Re2001.Name, Re2001.Airborne, Re2001.Landing,
                    V156.Name, V156.Airborne, V156.Landing,
                },
            },
        };
    }
}
