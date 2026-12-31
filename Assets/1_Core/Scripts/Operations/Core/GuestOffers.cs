using System;
using System.Linq;

namespace Codetective.Operations
{
    // A need belongs to a visit. It can be met before or after the guest mentions it.
    [Serializable]
    public sealed class GuestWish
    {
        public string itemId, reply;

        public static GuestWish[] CopyAll(GuestWish[] source) => (source ?? Array.Empty<GuestWish>())
            .Select(w => w == null ? null : (GuestWish)w.MemberwiseClone()).ToArray();

        public static void Validate(GuestWish[] wishes)
        {
            if (wishes == null) return;
            if (wishes.Any(w => w == null || !CommandParser.IsIdentifier(w.itemId) || string.IsNullOrWhiteSpace(w.reply)) ||
                wishes.Select(w => w.itemId).Distinct().Count() != wishes.Length)
                throw new CommandException("필요한 비품과 받은 뒤의 대사를 확인하세요. 같은 비품은 한 번만 설정할 수 있습니다.");
        }
    }

    public readonly struct GuestOffer
    {
        public readonly bool Accepted;
        public readonly string Reply;
        public GuestOffer(bool accepted, string reply) { Accepted = accepted; Reply = reply; }
    }

    public sealed partial class KernelRuntime
    {
        public const string GuestCoffeeId = "desk.guest-coffee", KernelCoffeeId = "desk.coffee";
        public static bool IsCoffeeCup(string id) => id == GuestCoffeeId || id == KernelCoffeeId;
        public string GuestCup => ActiveVisit?.coffeeCupId;
        public bool CanOfferToGuest => ActiveVisit?.phase == VisitPhase.Talking && CurrentConsultation != null;

        // Called only by a physical handoff or the isolated clinic preview. Never infer
        // ownership from a cipher, the visible text, or a similarly named prop.
        public GuestOffer OfferToGuest(string id)
        {
            var visit = ActiveVisit;
            if (!CanOfferToGuest || string.IsNullOrWhiteSpace(id))
                throw new CommandException("상담 중인 손님에게만 물건을 건넬 수 있습니다.");
            var definition = appointmentDefinitions[visit.id];
            var line = CurrentConsultation;
            // Existing scripted returns (e.g. June's pass) retain their authored branch.
            int choice = -1;
            for (int i = 0; i < line.ResponseCount; i++)
            {
                var route = ConsultationFlow.Route(line, i);
                if (route?.exchange != ConsultationExchange.ToGuest || route.itemId != id ||
                    ConsultationChoiceDenial(i, id) != null) continue;
                if (choice >= 0) return new GuestOffer(false, "어떤 뜻으로 건네시는 건가요? 대답을 골라 주세요.");
                choice = i;
            }
            if (choice >= 0)
            {
                ReplyToConsultationChoice(choice, id);
                return new GuestOffer(true, "");
            }

            string reply, title;
            if (IsCoffeeCup(id))
            {
                if (!string.IsNullOrEmpty(visit.coffeeCupId))
                    return new GuestOffer(false, string.IsNullOrWhiteSpace(definition.secondCupReply)
                        ? "아직 마시고 있어요. 한 잔이면 충분해요." : definition.secondCupReply);
                if (id == KernelCoffeeId && !CoffeeReceived) throw new CommandException("먼저 커피를 받아야 합니다.");
                visit.coffeeCupId = id;
                if (id == KernelCoffeeId) CoffeeReceived = false;
                SetItemStorage(id, null);
                title = "커피";
                reply = string.IsNullOrWhiteSpace(definition.coffeeReply) ? "고맙습니다. 잠깐 한 모금만 마실게요." : definition.coffeeReply;
            }
            else
            {
                GuestWish wish = definition.wishes.FirstOrDefault(w => w.itemId == id);
                if (wish == null || !SupplyAvailable(id))
                {
                    bool customRepeat = !string.IsNullOrWhiteSpace(definition.repeatDeclineReply);
                    int turn = visit.declinedOffers++ % (customRepeat ? 2 : 3);
                    Revision++;
                    NarrativeUpdated();
                    if (turn == 1 && customRepeat) return new GuestOffer(false, definition.repeatDeclineReply);
                    return new GuestOffer(false, turn == 0 && !string.IsNullOrWhiteSpace(definition.declineReply)
                        ? definition.declineReply : turn == 0 ? "고맙지만 저는 괜찮아요." :
                          turn == 1 ? "이게 뭐죠? 선생님이 쓰시는 거 아니에요?" : "마음만 받을게요.");
                }
                SetItemStorage(ParcelStorageId(id), null);
                SetTrigger(SupplyGivenTrigger(id), true);
                reply = wish.reply;
                title = ClinicItemName(id);
            }
            visit.replies = (visit.replies ?? Array.Empty<string>()).Append(TimeOfDay(Minute) + "  [" + title + " 전달] " + reply).ToArray();
            // The visitor pauses to react without selecting an answer, resetting
            // the response timer, or interrupting an ongoing line.
            Revision++;
            NarrativeUpdated();
            return new GuestOffer(true, reply);
        }
    }
}
