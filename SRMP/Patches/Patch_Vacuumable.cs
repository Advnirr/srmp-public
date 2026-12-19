using HarmonyLib;
using SRMultiplayer.Networking;
using SRMultiplayer.Packets;
using System.Collections;
using Lidgren.Network;
using UnityEngine;

namespace SRMultiplayer.Patches
{
    [HarmonyPatch(typeof(Vacuumable))]
    [HarmonyPatch("capture")]
    class Vacuumable_capture
    {
        static void Prefix(Vacuumable __instance)
        {
            if (!Globals.IsMultiplayer) return;
            
            var netActor = __instance.GetComponent<NetworkActor>();
            if (netActor != null && (Globals.IsClient || !netActor.IsLocal))
            {
                netActor.TakeOwnership();
            }
        }
    }

    [HarmonyPatch(typeof(WeaponVacuum), "StartConsuming")]
    class WeaponVacuum_StartConsuming
    {
        static int nextTicket;

        static void Postfix(Vacuumable __0, ref IEnumerator __result)
        {
            if (!Globals.IsClient || __0 == null) return;
            var actor = __0.GetComponent<NetworkActor>();
            if (actor == null || actor.PickupTicket != 0) return;
            if (++nextTicket == 0) ++nextTicket;
            __result = AwaitReservation(__result, actor, nextTicket);
        }

        static IEnumerator AwaitReservation(IEnumerator animation, NetworkActor actor, int ticket)
        {
            var request = new PacketActorPickup { ID = actor.ID, Ticket = ticket };
            actor.PickupTicket = ticket;
            actor.PickupReply = PacketActorPickup.Request;
            var deadline = Time.realtimeSinceStartup + 4f;
            try
            {
                request.Send(NetDeliveryMethod.ReliableOrdered);
                // Run the normal suction animation in parallel with the round trip.
                // Its next step calls TryConsume and handles failure (release + scale).
                if (!animation.MoveNext()) yield break;
                yield return animation.Current;
                while (actor != null && actor.PickupReply == PacketActorPickup.Request &&
                       Globals.IsClient && Globals.GameLoaded && Time.realtimeSinceStartup < deadline)
                    yield return null;
                if (Globals.IsClient && Globals.GameLoaded)
                    while (animation.MoveNext()) yield return animation.Current;
            }
            finally
            {
                if (actor.PickupTicket == ticket)
                {
                    actor.PickupTicket = 0;
                    if (Globals.IsClient)
                    {
                        request.Action = PacketActorPickup.Cancel;
                        request.Send(NetDeliveryMethod.ReliableOrdered);
                    }
                }
            }
        }
    }

    [HarmonyPatch(typeof(Vacuumable), "TryConsume")]
    class Vacuumable_TryConsume
    {
        static bool Prefix(Vacuumable __instance, object ___consume, out NetworkActor __state)
        {
            __state = null;
            if (!Globals.IsMultiplayer) return true;
            var actor = __instance.GetComponent<NetworkActor>();
            if (actor == null || !actor.IsLocal || !Globals.GameLoaded ||
                !Globals.Actors.TryGetValue(actor.ID, out var current) || current != actor) return false;
            if (Globals.IsClient && (actor.PickupTicket == 0 || actor.PickupReply != PacketActorPickup.Granted))
                return false;
            if (Globals.IsServer && actor.PickupTicket != 0) return false;
            if (___consume == null)
            {
                __state = actor;
                if (Globals.IsServer) actor.PickupTicket = -1;
            }
            return true;
        }

        static void Postfix(NetworkActor __state, bool __result)
        {
            if (__state == null) return;
            if (!__result)
            {
                if (Globals.IsServer) __state.PickupTicket = 0;
                return;
            }
            // Commit before Unity's deferred OnDestroy. OnDisable must not release
            // ownership between the inventory credit and the removal packet.
            if (Globals.Actors.Remove(__state.ID))
                new PacketActorDestroy { ID = __state.ID }.Send(NetDeliveryMethod.ReliableOrdered);
            __state.PickupTicket = 0;
        }
    }
}