using System.Collections.Generic;
using System.Linq;
using Codetective.Interaction;
using Codetective.Operations;
using UnityEngine;

namespace Codetective.Gameplay
{
    public sealed partial class KernelGameController
    {
        private int clinicRevision;
        private bool hasOverflow, retryDeliveryPlacement;
        private readonly Dictionary<string, ClinicItem> clinicItems = new Dictionary<string, ClinicItem>();

        private void SyncClinicItems()
        {
            RegisterClinicItems();
            PlaceClinicItems();
        }

        private void RegisterClinicItems()
        {
            clinicRevision = Runtime.ParcelRevision;
            string[] present = Runtime.ClinicItemIds();
            foreach (string id in clinicItems.Keys.Except(present).ToArray())
            {
                var prop = clinicItems[id];
                Carry.ReturnToDesk(prop.Item);
                prop.gameObject.SetActive(false);
                ProfileModelUtility.Dispose(prop.gameObject);
                clinicItems.Remove(id);
            }
            foreach (string id in present)
            {
                if (!clinicItems.TryGetValue(id, out var prop))
                {
                    prop = new GameObject(KernelRuntime.ParcelStorageId(id)).AddComponent<ClinicItem>();
                    var catalog = sessionScenario != null ? sessionScenario.profiles : null;
                    prop.Initialize(id, Runtime.ClinicItemName(id), catalog?.Find(id) as ToolProfileAsset, Carry, font, catalog?.RoomProp(id));
                    clinicItems.Add(id, prop);
                }
                // The original stays visible while the Thread is coming to collect it.
                prop.Item.enabled = prop.IsRoomProp || Runtime.IsInClinic(id);
            }
        }

        private void PlaceClinicItems()
        {
            hasOverflow = false;
            foreach (var prop in clinicItems.Values)
            {
                HoldableItem item = prop.Item;
                if (item.IsStored || item.IsHeld) continue;
                // Saved locations have already been restored. New supplies use empty
                // drawer cells, with the desktop as a fallback in a full office.
                if (Runtime.IsClinicSupply(prop.ObjectId) && storageSurfaces.AsEnumerable().Reverse()
                    .Any(s => s.TryStockDrawer(item)))
                {
                    StoredItem(item);
                    continue;
                }
                var anchor = coffeeAnchor != null ? coffeeAnchor.position : new Vector3(0.25f, 0.9f, -2.55f);
                var point = anchor - Vector3.right * 0.20f;
                if (desktopPlacement != null)
                {
                    var surface = desktopPlacement.transform;
                    var bounds = desktopPlacement.LocalBounds;
                    Vector3 local = bounds.ClosestPoint(surface.InverseTransformPoint(point));
                    local.y = bounds.min.y;
                    point = surface.TransformPoint(local);
                    if (TryPlaceDelivery(item, point, anchor))
                    {
                        StoredItem(item);
                        continue;
                    }
                }
                // A full tabletop leaves the delivery within reach on top of the pile.
                // Recheck when the player moves something.
                hasOverflow = true;
                Runtime.SetItemStorage(item.Id, null);
                float height = point.y;
                void StackAbove(HoldableItem other)
                {
                    if (item == other || other.IsHeld) return;
                    Vector3 offset = other.transform.position + other.PlacementOffset - point;
                    Vector3 span = (item.PlacementSize + other.PlacementSize) * 0.5f;
                    if (Mathf.Abs(offset.x) < span.x && Mathf.Abs(offset.z) < span.z)
                        height = Mathf.Max(height, point.y + offset.y + other.PlacementSize.y * 0.5f);
                }
                if (desktopPlacement != null)
                    foreach (var other in desktopPlacement.Contents) StackAbove(other);
                foreach (var other in clinicItems.Values)
                {
                    if (other == prop) break;
                    if (!other.Item.IsStored) StackAbove(other.Item);
                }
                point.y = height + item.PlacementSize.y * 0.5f;
                item.transform.position = point - item.PlacementOffset;
            }
            retryDeliveryPlacement = false;
        }

        private bool TryPlaceDelivery(HoldableItem item, Vector3 point, Vector3 coffee)
        {
            // Search around the coffee drop first. Keep the cup's spot free even before it arrives.
            float radius = 0.08f + Mathf.Max(item.PlacementSize.x, item.PlacementSize.z) * 0.5f;
            bool Place(Vector3 local)
            {
                if (desktopPlacement.OverlapsPickup(item, local, Carry.HeldItem)) return false;
                var delta = desktopPlacement.transform.TransformPoint(local) + desktopPlacement.transform.rotation * item.PlacementOffset - coffee;
                return delta.x * delta.x + delta.z * delta.z >= radius * radius &&
                    Carry.RestoreStorage(item, desktopPlacement, local);
            }
            for (int ring = 0; ring <= 6; ring++)
                for (int z = -ring; z <= ring; z++)
                    for (int x = -ring; x <= ring; x++)
                    {
                        if (Mathf.Max(Mathf.Abs(x), Mathf.Abs(z)) != ring) continue;
                        var candidate = point + new Vector3(x, 0, z) * 0.05f;
                        if (desktopPlacement.TryGetPosition(item, candidate, out var local) && Place(local)) return true;
                    }
            return desktopPlacement.TryGetPosition(item, out var fallback) && Place(fallback);
        }

        private string guestRemark;
        private float guestRemarkUntil;
        private ConsultationLine remarkLine;
        internal string GuestRemark => Time.unscaledTime < guestRemarkUntil &&
            ReferenceEquals(remarkLine, Runtime.CurrentConsultation) ? guestRemark : null;

        private void OfferToVisitor(HoldableItem item)
        {
            if (!Runtime.CanOfferToGuest || Runtime.IsDayEnded || !Carry.CanManipulate ||
                !Carry.IsPlacing || Carry.HeldItem != item) return;
            var prop = item.GetComponent<ClinicItem>();
            string id = prop != null ? prop.ObjectId : item.Id;
            if (string.IsNullOrWhiteSpace(id)) return;
            GuestOffer result = Runtime.OfferToGuest(id);
            const float duration = 3.5f;
            visits?.ReactToOffer(Carry, result.Accepted, KernelRuntime.IsCoffeeCup(id), result.Reply, duration);
            guestRemark = result.Reply;
            guestRemarkUntil = Time.unscaledTime + duration;
            remarkLine = Runtime.CurrentConsultation;
            if (!result.Accepted) return;
            if (KernelRuntime.IsCoffeeCup(id))
            {
                Carry.ReturnToDesk(item);
                item.gameObject.SetActive(false);
            }
            else SyncClinicItems();
        }

        internal void GiveToThread(ClinicItem prop, ThreadAgent agent)
        {
            if (!CanGive(prop) || Runtime.ThreadHandoffDenial(agent) != null) return;
            Runtime.HandItemToThread(prop.ObjectId, agent.Id);
            if (desktopPlacement != null && prop.Item.PickupSurface == desktopPlacement)
            {
                Carry.PutDown();
                if (prop.Item.IsStored) StoredItem(prop.Item);
            }
            else Carry.ReturnToDesk(prop.Item);
            SyncClinicItems();
        }

        internal void GiveToGuest(ClinicItem prop, ConsultationLine line, int index)
        {
            if (!CanGive(prop) || !ReferenceEquals(line, Runtime.CurrentConsultation) ||
                ConsultationFlow.Route(line, index)?.exchange != ConsultationExchange.ToGuest ||
                Runtime.ConsultationChoiceDenial(index, prop.ObjectId) != null) return;
            Runtime.ReplyToConsultationChoice(index, prop.ObjectId);
            SyncClinicItems();
        }

        private bool CanGive(ClinicItem prop) => prop != null && Carry.CanManipulate && Carry.IsExamining &&
            Carry.HeldItem == prop.Item && Runtime.IsInClinic(prop.ObjectId) && !Runtime.IsDayEnded;
    }
}
