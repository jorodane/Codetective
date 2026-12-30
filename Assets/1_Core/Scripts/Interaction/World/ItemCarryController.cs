using System;
using System.Collections.Generic;
using UnityEngine;

namespace Codetective.Interaction
{
    /// <summary>One evidence object at a time. Placing it is a separate, cursor-driven interaction.</summary>
    [DisallowMultipleComponent]
    public sealed class ItemCarryController : MonoBehaviour
    {
        [SerializeField] private Transform hand;
        [Tooltip("Preplaced holdable items. Spawned items register explicitly with Register.")]
        [SerializeField] private HoldableItem[] sceneItems = Array.Empty<HoldableItem>();
        private readonly Dictionary<string, HoldableItem> registeredItems = new Dictionary<string, HoldableItem>(StringComparer.Ordinal);
        public HoldableItem HeldItem { get; private set; }
        public event Action<HoldableItem> Used;
        public event Action<HoldableItem> PickedUp;
        public event Action<HoldableItem> Placed;
        public bool IsPlacing { get; private set; }
        public bool IsDragging { get; private set; }
        public bool IsExamining => isActiveAndEnabled && !sessionEnded && presentationVisible && HeldItem != null && !IsPlacing;
        public Camera ViewCamera => hand != null ? hand.GetComponent<Camera>() : null;
        public bool OverRecipient { get; private set; }
        public bool PlacementValid { get; private set; }
        public Func<bool> ManipulationAllowed { get; set; }
        public bool CanManipulate => isActiveAndEnabled && !sessionEnded && (ManipulationAllowed == null || ManipulationAllowed());
        private const string PlacementPrompt = "놓을 곳을 선택하세요 · 서랍 앞면을 누르면 열거나 닫습니다";
        public string PlacementHint { get; private set; }
        private GameObject preview;
        private Material previewMaterial;
        private ItemPlacementSurface destination;
        private ItemPlacementSurface.Placement destinationPlacement;
        private bool sessionEnded;
        private bool presentationVisible = true;
        private bool returnDragOnUpdate;
        public void Initialize(Transform camera)
        {
            hand = camera;
            foreach (HoldableItem item in sceneItems) Register(item);
        }
        public void Register(HoldableItem item)
        {
            if (item == null) return;
            item.Register(this);
            if (!string.IsNullOrEmpty(item.Id)) registeredItems[item.Id] = item;
        }
        public HoldableItem RegisteredItem(string id) =>
            id != null && registeredItems.TryGetValue(id, out HoldableItem item) && item != null ? item : null;

        internal void Unregister(HoldableItem item)
        {
            if (!string.IsNullOrEmpty(item.Id) && registeredItems.TryGetValue(item.Id, out HoldableItem registered) &&
                ReferenceEquals(registered, item)) registeredItems.Remove(item.Id);
        }
        public void SetPresentationVisible(bool visible)
        {
            presentationVisible = visible && isActiveAndEnabled && !sessionEnded;
            if (HeldItem != null) HeldItem.SetPresentationVisible(presentationVisible);
        }
        private void LateUpdate()
        {
            if (returnDragOnUpdate)
            {
                returnDragOnUpdate = false;
                PutDown();
            }
            else if (IsExamining) HeldItem.FrameForInspection(ViewCamera, Time.unscaledDeltaTime);
        }
        public void RotateInspection(Vector2 degrees) { if (CanManipulate && IsExamining) HeldItem.RotateInspection(degrees); }
        public void ZoomInspection(float wheel) { if (CanManipulate && IsExamining) HeldItem.ZoomInspection(wheel); }
        public void ResetInspectionRotation() { if (CanManipulate && IsExamining) HeldItem.ResetInspectionRotation(); }
        public void ShowAlternateInspectionView() { if (CanManipulate && IsExamining) HeldItem.ShowAlternateInspectionView(); }
        public bool TryPickup(HoldableItem item)
        {
            if (!PickUp(item)) return false;
            PickedUp?.Invoke(item);
            return true;
        }
        private bool PickUp(HoldableItem item)
        {
            if (!CanManipulate || hand == null || HeldItem != null || item == null || !item.isActiveAndEnabled || (item.IsStored && !item.Storage.CanRetrieve)) return false;
            Register(item); HeldItem = item; item.PickUp(hand);
            if (!presentationVisible) item.SetPresentationVisible(false);
            return true;
        }
        public bool TryUse(bool textInputFocused)
        {
            if (!CanManipulate || textInputFocused || HeldItem == null || IsPlacing) return false;
            HoldableItem item = HeldItem;
            item.InvokeUse(); Used?.Invoke(item); return true;
        }
        public void PutDown()
        {
            Vector3 start = ReleasePoint;
            Quaternion facing = ReleaseFacing;
            CancelPlacement();
            if (HeldItem == null) return;
            HoldableItem item = HeldItem; ItemPlacementSurface source = item.PickupSurface;
            HeldItem = null; item.PutDown();
            ItemLanding.Play(item, start, facing, true);
            if (source != null && item.Storage != source)
            {
                source.SettleContents(Placed);
                Placed?.Invoke(item);
            }
        }
        public bool BeginPlacement()
        {
            if (!CanManipulate || HeldItem == null || IsPlacing) return false;
            IsPlacing = true; destination = null; PlacementValid = false;
            PlacementHint = PlacementPrompt;
            SetPresentationVisible(false);
            preview = new GameObject("ItemPlacementPreview");
            Shader shader = Resources.Load<Shader>("PlacementPreview");
            if (shader == null) { CancelPlacement(); return false; }
            previewMaterial = new Material(shader);
            CopyShape(HeldItem, preview.transform, previewMaterial);
            preview.SetActive(false); return true;
        }

        // An unregistered, mesh-only copy for a handoff. The item can be
        // consumed immediately, even when the gesture is skipped or interrupted.
        public Transform CopyVisual(HoldableItem item)
        {
            if (item == null) return null;
            var visual = new GameObject("HandoffVisual").transform;
            visual.position = item == HeldItem ? ReleasePoint : item.transform.position;
            visual.rotation = item == HeldItem && IsPlacing && preview != null && preview.activeSelf
                ? preview.transform.rotation : item.transform.rotation * Quaternion.Inverse(item.PlacementRotation);
            CopyShape(item, visual, null);
            return visual;
        }

        private Quaternion ReleaseFacing => HeldItem == null ? Quaternion.identity :
            preview != null && preview.activeSelf ? preview.transform.rotation * HeldItem.PlacementRotation : HeldItem.transform.rotation;
        private Vector3 ReleasePoint => preview != null && preview.activeSelf ? preview.transform.position :
            HeldItem != null ? HeldItem.transform.position : transform.position;

        private static void CopyShape(HoldableItem item, Transform root, Material tint)
        {
            Transform shape = new GameObject("PlacementShape").transform; shape.SetParent(root, false);
            shape.localRotation = item.PlacementRotation; shape.localScale = item.RestingWorldScale;
            Transform visual = item.PlacementVisual;
            MeshFilter[] meshes = visual != null ? visual.GetComponentsInChildren<MeshFilter>(true) : item.GetComponentsInChildren<MeshFilter>();
            foreach (MeshFilter source in meshes)
            {
                if (source.sharedMesh == null) continue;
                var part = new GameObject("PreviewMesh", typeof(MeshFilter), typeof(MeshRenderer)); part.transform.SetParent(shape, false);
                part.GetComponent<MeshFilter>().sharedMesh = source.sharedMesh;
                part.transform.localPosition = item.transform.InverseTransformPoint(source.transform.position);
                part.transform.localRotation = Quaternion.Inverse(item.transform.rotation) * source.transform.rotation;
                Vector3 scale = item.transform.lossyScale, partScale = source.transform.lossyScale;
                part.transform.localScale = new Vector3(partScale.x / scale.x, partScale.y / scale.y, partScale.z / scale.z);
                Renderer renderer = part.GetComponent<Renderer>();
                if (tint != null) renderer.sharedMaterial = tint;
                else if (source.TryGetComponent(out MeshRenderer original)) renderer.sharedMaterials = original.sharedMaterials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; renderer.receiveShadows = false;
            }
        }
        public bool BeginDrag(HoldableItem item)
        {
            if (!PickUp(item)) return false;
            if (!BeginPlacement()) { PutDown(); return false; }
            IsDragging = true;
            return true;
        }
        public void FinishDrag(Vector2 point, bool pointerBlocked, ItemPlacementSurface tray)
        {
            if (IsDragging && (pointerBlocked || !TryPlaceAtScreenPoint(point, tray))) PutDown();
        }
        public void CancelDrag()
        {
            if (IsDragging) PutDown();
        }
        public void DeferDragCancellation()
        {
            if (!IsDragging) return;
            returnDragOnUpdate = true;
            HidePlacementPreview();
        }
        public bool TryDropOn(ItemDropTarget target)
        {
            if (!CanManipulate || !IsPlacing || HeldItem == null || target == null || !target.CanReceive) return false;
            HoldableItem offered = HeldItem;
            try { target.Receive(offered); }
            finally
            {
                // Acceptance removes the physical object. A refusal or a stale
                // target leaves it in hand, so restore the exact pickup position.
                if (ReferenceEquals(HeldItem, offered)) PutDown();
            }
            return true;
        }
        public void UpdatePlacement(Vector2 point, bool pointerBlocked = false, ItemPlacementSurface tray = null, ItemDropTarget recipient = null)
        {
            if (!IsPlacing || HeldItem == null || preview == null) return;
            destination = null; PlacementValid = OverRecipient = false;
            if (pointerBlocked) { HidePlacementPreview(); return; }
            Camera camera = ViewCamera;
            if (camera == null) { HidePlacementPreview(); return; }
            Ray ray = camera.ScreenPointToRay(point);
            if (recipient != null && recipient.CanReceive)
            {
                PlacementValid = OverRecipient = true;
                PlacementHint = recipient.Caption;
                preview.transform.SetPositionAndRotation(ray.GetPoint(1), Quaternion.identity);
                preview.SetActive(true);
                previewMaterial.SetColor("_Tint", new Color32(255, 215, 134, 179));
                return;
            }
            Vector3 location = ray.GetPoint(1); Quaternion rotation = Quaternion.identity;
            destination = tray;
            if (destination == null)
            {
                RaycastHit[] hits = Physics.RaycastAll(ray, 10, ~0, QueryTriggerInteraction.Collide);
                Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                foreach (RaycastHit hit in hits)
                {
                    ItemPlacementSurface surface = hit.collider.GetComponentInParent<ItemPlacementSurface>();
                    HoldableItem other = hit.collider.GetComponentInParent<HoldableItem>();
                    if (surface == null && other != null) surface = other.Storage;
                    if (surface != null && surface.IsContainer && !surface.Drawer.IsOpen) continue;
                    if (surface == null && hit.collider.GetComponentInParent<SlidingDrawer>() != null && hit.collider.GetComponent<DrawerFrontTarget>() == null) continue;
                    if (surface == null && other == null && hit.collider.isTrigger && hit.collider.GetComponent<DrawerFrontTarget>() == null) continue;
                    location = hit.point;
                    destination = surface;
                    break;
                }
            }
            if (destination != null)
            {
                PlacementValid = destination.TryGetPlacement(HeldItem, ray, out destinationPlacement);
                location = destination.transform.TransformPoint(destinationPlacement.Position);
                rotation = destination.transform.rotation;
            }
            preview.transform.SetPositionAndRotation(location, rotation); preview.SetActive(true);
            previewMaterial.SetColor("_Tint", PlacementValid ? new Color32(168, 220, 194, 176) : new Color32(244, 120, 96, 153));
            PlacementHint = PlacementValid ? "클릭하여 놓기 · 우클릭으로 돌아가기" : "이곳에는 놓을 수 없습니다 · 우클릭으로 돌아가기";
        }
        public bool TryPlaceAtScreenPoint(Vector2 point, ItemPlacementSurface tray = null)
        {
            UpdatePlacement(point, false, tray);
            return PlacementValid && CommitPlacement(destination, destinationPlacement);
        }
        public bool TryPlaceOn(ItemPlacementSurface surface) => TryPlaceOn(surface, null);
        public bool TryPlaceOn(ItemPlacementSurface surface, Vector3 worldPoint) => TryPlaceOn(surface, (Vector3?)worldPoint);
        private bool TryPlaceOn(ItemPlacementSurface surface, Vector3? worldPoint)
        {
            return surface != null && HeldItem != null && surface.TryGetPlacement(HeldItem, worldPoint, out var placement) && CommitPlacement(surface, placement);
        }
        private bool CommitPlacement(ItemPlacementSurface surface, ItemPlacementSurface.Placement placement)
        {
            if (!CanManipulate || !IsPlacing || surface == null || HeldItem == null) return false;
            HoldableItem item = HeldItem;
            ItemPlacementSurface source = item.PickupSurface;
            Vector3 start = ReleasePoint;
            Quaternion facing = ReleaseFacing;
            if (!surface.PlaceAt(item, placement)) return false;
            HeldItem = null; CancelPlacement();
            ItemLanding.Play(item, start, facing, false);
            if (source != null) source.SettleContents(Placed);
            Placed?.Invoke(item); return true;
        }
        public void HidePlacementPreview()
        {
            if (preview != null) preview.SetActive(false);
            OverRecipient = PlacementValid = false;
            if (IsPlacing) PlacementHint = PlacementPrompt;
            destination = null;
        }
        public void CancelPlacement()
        {
            IsPlacing = false; IsDragging = false; OverRecipient = PlacementValid = false; destination = null;
            Discard(preview); Discard(previewMaterial);
            preview = null; previewMaterial = null; SetPresentationVisible(true);
        }
        public void ReturnToDesk(HoldableItem item)
        {
            if (item == null) return;
            ItemPlacementSurface source = item.Storage != null ? item.Storage : item.PickupSurface;
            if (HeldItem == item) { CancelPlacement(); HeldItem = null; }
            item.ReturnHome();
            if (source != null) source.SettleContents(Placed);
        }
        public bool RestoreStorage(HoldableItem item, ItemPlacementSurface surface)
        { return item != null && surface != null && !item.IsHeld && surface.RestorePlacement(item); }
        public bool RestoreStorage(HoldableItem item, ItemPlacementSurface surface, Vector3 localPosition, int drawerSlot = 0)
        {
            return item != null && surface != null && !item.IsHeld && surface.RestorePlacement(item, localPosition, drawerSlot);
        }
        private static void Discard(UnityEngine.Object value)
        { if (value == null) return; if (Application.isPlaying) Destroy(value); else DestroyImmediate(value); }
        // Disabling suspends the held object. Reparenting here is illegal while the
        // camera (or the item's resting parent) is itself changing activation state.
        private void OnDisable() { DeferDragCancellation(); CancelPlacement(); SetPresentationVisible(false); }
        private void OnEnable() { if (!sessionEnded && !returnDragOnUpdate) SetPresentationVisible(true); }
        public void EndSession()
        {
            sessionEnded = true; returnDragOnUpdate = false; CancelPlacement(); SetPresentationVisible(false); HeldItem = null;
        }
        private void OnDestroy() => EndSession();
    }
}
