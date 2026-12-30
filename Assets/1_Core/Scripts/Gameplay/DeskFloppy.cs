using Codetective.Interaction;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    // Desk and terminal share one media ID. The drive owns a mounted disk, the desk owns a loose one.
    internal sealed class DeskFloppy : LabeledDeskItem
    {
        public bool Program { get; private set; }

        public void Initialize(FloppyDisk disk, ItemCarryController carry, Font font)
        {
            Program = disk.program;
            Vector3 size = Program ? new Vector3(0.090f, 0.0048f, 0.094f) : new Vector3(0.133f, 0.0032f, 0.133f);
            gameObject.AddComponent<BoxCollider>().size = size;
            Item = gameObject.AddComponent<HoldableItem>();
            Item.ConfigurePaper(size);
            Item.ConfigureInspectionView("뒷면 보기", new Vector3(0, 180, 0));
            float face = Program ? 0.00227f : 0.00150f;
            float width = Program ? 0.064f : 0.096f;
            float z = Program ? -0.018f : 0.043f;
            Color dark = new Color(0.045f, 0.042f, 0.035f);
            if (!ClinicPropModels.TryAttach(transform, Program ? "Floppy35" : "Floppy525"))
            {
                Part("Jacket", dark, 0, 0, size.x, size.z, 0, 2 * face);
                Part("Label", Color.white, 0, z, width, 0.027f, face);
            }
            AddLabel(carry, font, width, face, z, dark, height: 0.024f);
            SetLabel(disk);
            carry.Register(Item);
        }

        public void SetLabel(FloppyDisk disk)
        {
            ink.text = disk.Code + "   /   " + (Program ? "1.44 MB" : "1.2 MB") + "\n" + disk.title;
            Item.Configure(disk.id, disk.Label, HeldItemUse.Floppy, description: Program ?
                "3.5인치 프로그램 디스켓\nB 드라이브에 넣으면 자료실에서 실행할 수 있다." :
                "5.25인치 사건 디스켓\nA 드라이브에 넣으면 이 사건에서 저장한 변수와 폴더를 볼 수 있다.");
        }
    }
}
