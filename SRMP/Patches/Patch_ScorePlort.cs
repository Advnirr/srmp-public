using HarmonyLib;
using SRMultiplayer.Networking;
using Lidgren.Network;
using SRMultiplayer.Packets;
using UnityEngine;

namespace SRMultiplayer.Patches
{
    [HarmonyPatch(typeof(ScorePlort))]
    [HarmonyPatch("OnTriggerEnter")]
    class ScorePlort_OnTriggerEnter
    {
        static bool Prefix(ScorePlort __instance, Collider col)
        {
            if (!Globals.IsMultiplayer) return true;
            if (!Globals.GameLoaded || Globals.HandlePacket) return false;

            var actor = col.GetComponent<NetworkActor>();
            return actor != null && actor.IsLocal && actor.PickupTicket == 0 &&
                   Globals.Actors.TryGetValue(actor.ID, out var current) && current == actor;
        }
    }

    [HarmonyPatch(typeof(Destroyer), "DestroyActor")]
    class ScorePlort_Sold
    {
        static void Prefix(GameObject __0, string __1)
        {
            // Only a successful physical deposit reaches this call. Retire the actor
            // before OnDisable releases ownership and OnDestroy runs at frame end.
            if (__1 != "ScorePlort.OnTriggerEnter" || !Globals.IsMultiplayer ||
                !Globals.GameLoaded || Globals.HandlePacket) return;

            var actor = __0.GetComponent<NetworkActor>();
            if (actor == null || !actor.IsLocal || !Globals.Actors.TryGetValue(actor.ID, out var current) ||
                current != actor) return;

            Globals.Actors.Remove(actor.ID);
            new PacketActorDestroy { ID = actor.ID }.Send(NetDeliveryMethod.ReliableOrdered);
        }
    }
}