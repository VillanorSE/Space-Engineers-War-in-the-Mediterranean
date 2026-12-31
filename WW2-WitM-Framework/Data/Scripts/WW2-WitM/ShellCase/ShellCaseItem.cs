// Gives WitM's empty shell case (Components-ShellCase.sbc) the model and the metal ring of the KGS pack's.
// The pack's own case can be picked up and melted down, and stays as it is: other KGS guns throw it out.
using Sandbox.Definitions;
using VRage.Game;
using VRage.Game.Components;
using VRage.Utils;

namespace WitM.ShellCase
{
    [MySessionComponentDescriptor(MyUpdateOrder.NoUpdate)]
    public class ShellCaseItem : MySessionComponentBase
    {
        private const string Ours = "WitM_ShellCase";
        private const string Theirs = "KGS_Type_3_APFSDS_Shell_Casing";

        public override void LoadData()
        {
            MyPhysicalItemDefinition ours, theirs;
            var items = MyDefinitionManager.Static;
            if (!items.TryGetPhysicalItemDefinition(new MyDefinitionId(typeof(MyObjectBuilder_Component), Ours), out ours)
                || !items.TryGetPhysicalItemDefinition(new MyDefinitionId(typeof(MyObjectBuilder_Component), Theirs), out theirs))
            {
                MyLog.Default.WriteLine("WitM shell case: no model from the KGS pack");
                return;
            }
            ours.Model = theirs.Model;
            ours.PhysicalMaterial = theirs.PhysicalMaterial;
        }
    }
}
