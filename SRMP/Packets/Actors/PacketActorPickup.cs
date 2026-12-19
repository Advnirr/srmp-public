using Lidgren.Network;

namespace SRMultiplayer.Packets
{
    [Packet(PacketType.ActorPickup)]
    public class PacketActorPickup : Packet
    {
        public const byte Request = 0, Granted = 1, Denied = 2, Cancel = 3;
        public int ID;
        public int Ticket;
        public byte Action;

        public PacketActorPickup() { }
        public PacketActorPickup(NetIncomingMessage im) { Deserialize(im); }
    }
}
