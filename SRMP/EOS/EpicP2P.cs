using Epic.OnlineServices;
using Epic.OnlineServices.P2P;
using System;
using System.Collections.Generic;
using Lidgren.Network;
using SRMultiplayer.Packets;

namespace SRMultiplayer.EpicSDK
{
    public abstract class EpicP2P
    {
        private const int ChunkSize = 1000;
        private sealed class IncompletePacket
        {
            public PacketType Type;
            public int Count;
            public int Next;
            public readonly List<byte> Data = new List<byte>();
        }
        private readonly Dictionary<ProductUserId, IncompletePacket> incompletePackets = new Dictionary<ProductUserId, IncompletePacket>();

        protected void ForgetFragments(ProductUserId peer) => incompletePackets.Remove(peer);

        protected void SendMessage(ProductUserId peer, IPacket packet, PacketReliability reliability)
        {
            var message = new NetOutgoingMessage { Data = Array.Empty<byte>() };
            packet.Serialize(message);
            var length = message.LengthBytes;
            var count = (length + ChunkSize - 1) / ChunkSize;
            if (count > byte.MaxValue)
            {
                SRMP.Log($"Packet {packet.GetPacketType()} exceeds the fragment limit: {length} bytes");
                return;
            }
            // The wire header has no message ID. Keep every multipart message contiguous.
            if (count > 1) reliability = PacketReliability.ReliableOrdered;
            var type = (ushort)packet.GetPacketType();
            for (int i = 0; i < count; ++i)
            {
                int offset = i * ChunkSize;
                int size = Math.Min(ChunkSize, length - offset);
                var data = new byte[4 + size];
                data[0] = (byte)type;
                data[1] = (byte)(type >> 8);
                data[2] = (byte)i;
                data[3] = (byte)count;
                Buffer.BlockCopy(message.Data, offset, data, 4, size);
                SendDataInternal(peer, data, reliability);
            }
        }

        protected bool ReadMessage(ProductUserId peer, ref NetIncomingMessage im, out PacketType type)
        {
            type = PacketType.Unknown;
            if (im.LengthBytes < 5) return false;
            type = (PacketType)im.ReadUInt16();
            int index = im.ReadByte(), count = im.ReadByte();
            if (index >= count) return false;
            int size = im.LengthBytes - 4;
            byte[] data;
            if (count == 1)
            {
                data = new byte[size];
                Buffer.BlockCopy(im.Data, 4, data, 0, size);
            }
            else
            {
                if (index == 0)
                    incompletePackets[peer] = new IncompletePacket { Type = type, Count = count };
                if (!incompletePackets.TryGetValue(peer, out var pending) || pending.Type != type ||
                    pending.Count != count || pending.Next != index) return false;
                pending.Data.AddRange(new ArraySegment<byte>(im.Data, 4, size));
                if (++pending.Next < count) return false;
                data = pending.Data.ToArray();
                incompletePackets.Remove(peer);
            }
            // Authentication uses a raw payload; other packets repeat their type.
            im = new NetIncomingMessage { Data = data, LengthBytes = data.Length };
            return type == PacketType.Authentication || (data.Length >= 2 && im.ReadUInt16() == (ushort)type);
        }
        
        private static SocketId SRMP_SOCKETID = new SocketId { SocketName = "SRMP" };

        private P2PInterface p2PInterface;
        private bool isServer;

        private ulong? notifyPeerConnectionRequestHandle;
        private ulong? notifyIncomingPacketQueueFullHandle;
        private ulong? notifyPeerConnectionClosedHandle;
        private ulong? notifyPeerConnectionEstablishedHandle;
        private ulong? notifyPeerConnectionInterruptedHandle;

        private readonly Queue<Action> queuedActions = new Queue<Action>();

        public EpicP2P(P2PInterface p2PInterface, bool isServer)
        {
            this.p2PInterface = p2PInterface;
            this.isServer = isServer;
        }

        public void Tick()
        {
            // Register peers before dispatching authentication received in the same tick.
            int count = queuedActions.Count;
            while (count-- > 0 && queuedActions.Count > 0)
                queuedActions.Dequeue()();
            Receive();
        }

        protected void SetRelayControl(RelayControl relayControl)
        {
            var setRelayControlOptions = new SetRelayControlOptions
            {
                RelayControl = relayControl
            };
            p2PInterface.SetRelayControl(ref setRelayControlOptions);
        }

        protected void SetupP2P()
        {
            var queueOptions = new SetPacketQueueSizeOptions
            {
                IncomingPacketQueueMaxSizeBytes = 128 * 1024 * 1024,
                OutgoingPacketQueueMaxSizeBytes = 128 * 1024 * 1024,
            };
            p2PInterface.SetPacketQueueSize(ref queueOptions);
            var addNotifyPeerConnectionRequestOptions = new AddNotifyPeerConnectionRequestOptions
            {
                LocalUserId = EpicApplication.Instance.Authentication.ProductUserId,
                SocketId = SRMP_SOCKETID
            };
            notifyPeerConnectionRequestHandle = p2PInterface.AddNotifyPeerConnectionRequest(ref addNotifyPeerConnectionRequestOptions, null, OnPeerConnectionRequest);

            var addNotifyIncomingPacketQueueFullOptions = new AddNotifyIncomingPacketQueueFullOptions();
            
            notifyIncomingPacketQueueFullHandle = p2PInterface.AddNotifyIncomingPacketQueueFull(ref addNotifyIncomingPacketQueueFullOptions, null, OnIncomingPacketQueueFull);

            var addNotifyPeerConnectionClosedOptions = new AddNotifyPeerConnectionClosedOptions
            {
                LocalUserId = EpicApplication.Instance.Authentication.ProductUserId,
                SocketId = SRMP_SOCKETID
            };
            notifyPeerConnectionClosedHandle = p2PInterface.AddNotifyPeerConnectionClosed(ref addNotifyPeerConnectionClosedOptions, null, OnPeerConnectionClosed);

            var addNotifyPeerConnectionEstablishedOptions = new AddNotifyPeerConnectionEstablishedOptions
            {
                LocalUserId = EpicApplication.Instance.Authentication.ProductUserId,
                SocketId = SRMP_SOCKETID
            };
            notifyPeerConnectionEstablishedHandle = p2PInterface.AddNotifyPeerConnectionEstablished(ref addNotifyPeerConnectionEstablishedOptions, null, OnPeerConnectionEstablished);

            var addNotifyPeerConnectionInterruptedOptions = new AddNotifyPeerConnectionInterruptedOptions
            {
                LocalUserId = EpicApplication.Instance.Authentication.ProductUserId,
                SocketId = SRMP_SOCKETID
            };
            notifyPeerConnectionInterruptedHandle = p2PInterface.AddNotifyPeerConnectionInterrupted(ref addNotifyPeerConnectionInterruptedOptions, null, OnPeerConnectionInterrupted);
            
        }

        public void Shutdown()
        {

            if (notifyPeerConnectionRequestHandle.HasValue)
            {
                p2PInterface.RemoveNotifyPeerConnectionRequest(notifyPeerConnectionRequestHandle.Value);
                notifyPeerConnectionRequestHandle = null;
            }
            if (notifyIncomingPacketQueueFullHandle.HasValue)
            {
                p2PInterface.RemoveNotifyIncomingPacketQueueFull(notifyIncomingPacketQueueFullHandle.Value);
                notifyIncomingPacketQueueFullHandle = null;
            }
            if (notifyPeerConnectionClosedHandle.HasValue)
            {
                p2PInterface.RemoveNotifyPeerConnectionClosed(notifyPeerConnectionClosedHandle.Value);
                notifyPeerConnectionClosedHandle = null;
            }
            if (notifyPeerConnectionEstablishedHandle.HasValue)
            {
                p2PInterface.RemoveNotifyPeerConnectionEstablished(notifyPeerConnectionEstablishedHandle.Value);
                notifyPeerConnectionEstablishedHandle = null;
            }
            if (notifyPeerConnectionInterruptedHandle.HasValue)
            {
                p2PInterface.RemoveNotifyPeerConnectionInterrupted(notifyPeerConnectionInterruptedHandle.Value);
                notifyPeerConnectionInterruptedHandle = null;
            }

            queuedActions.Clear();
            incompletePackets.Clear();
            OnShutdown();
        }

        public virtual void OnShutdown() { }

        private void Receive()
        {
            var getNextReceivedPacketSizeOptions = new GetNextReceivedPacketSizeOptions()
            {
                LocalUserId = EpicApplication.Instance.Authentication.ProductUserId,
                RequestedChannel = 0
            };
            while (true)
            {
                var result = p2PInterface.GetNextReceivedPacketSize(ref getNextReceivedPacketSizeOptions, out uint outPacketSizeBytes);

                if(result != Result.Success || outPacketSizeBytes == 0)
                {
                    break;
                }

                var receivePacketOptions = new ReceivePacketOptions()
                {
                    LocalUserId = EpicApplication.Instance.Authentication.ProductUserId,
                    RequestedChannel = 0,
                    MaxDataSizeBytes = outPacketSizeBytes
                };

                ProductUserId senderUserId = null;
                SocketId socketId = SocketId.Empty;
                ArraySegment<byte> buffer = new ArraySegment<byte>(new byte[outPacketSizeBytes]);
                var received = p2PInterface.ReceivePacket(ref receivePacketOptions, ref senderUserId, ref socketId, out byte outChannel, buffer, out uint outBytesWritten);
                if (received != Result.Success) break;
                if (senderUserId == null || socketId.SocketName != SRMP_SOCKETID.SocketName || outBytesWritten < 4) continue;
                var incomingMessage = new NetIncomingMessage { Data = buffer.Array, LengthBytes = (int)outBytesWritten };
                OnMessageReceived(senderUserId, outChannel, ref incomingMessage);
            }
        }

        public virtual void OnMessageReceived(ProductUserId senderUserId, byte channel, ref NetIncomingMessage im)
        {
            
        }

        protected void SendDataInternal(ProductUserId receiverUserId, byte[] data, PacketReliability packetReliability = PacketReliability.ReliableOrdered)//, byte channel = 0)
        {
            var sendPacketOptions = new SendPacketOptions()
            {
                AllowDelayedDelivery = false,
                DisableAutoAcceptConnection = true,
                LocalUserId = EpicApplication.Instance.Authentication.ProductUserId,
                Reliability = packetReliability,
                Channel = 0,
                RemoteUserId = receiverUserId,
                SocketId = SRMP_SOCKETID,
                Data = new ArraySegment<byte>(data)
            };
            var result = p2PInterface.SendPacket(ref sendPacketOptions);
            if(result != Result.Success)
            {
                SRMP.Log($"Failed to send packet: Error - {result}");
            }
        }

        private void OnPeerConnectionInterrupted(ref OnPeerConnectionInterruptedInfo data)
        {
            var queuedData = data;
            queuedActions.Enqueue(() =>
            {
                OnConnectionInterrupted(queuedData.RemoteUserId);
            });
        }

        public virtual void OnConnectionInterrupted(ProductUserId remoteUserId)
        {
            
        }

        private void OnPeerConnectionEstablished(ref OnPeerConnectionEstablishedInfo data)
        {
            SRMP.Log("Peer connection established!");
            var queuedData = data;
            queuedActions.Enqueue(() =>
            {
                OnConnected(queuedData.RemoteUserId, queuedData.NetworkType, queuedData.ConnectionType);
            });
        }

        public virtual void OnConnected(ProductUserId remoteUserId, NetworkConnectionType networkType, ConnectionEstablishedType connectionType) { }

        private void OnPeerConnectionClosed(ref OnRemoteConnectionClosedInfo data)
        {
            var queuedData = data;
            queuedActions.Enqueue(() =>
            {
                OnDisconnected(queuedData.RemoteUserId, queuedData.Reason);
            });
        }

        public virtual void OnDisconnected(ProductUserId remoteUserId, ConnectionClosedReason reason) { }

        private void OnIncomingPacketQueueFull(ref OnIncomingPacketQueueFullInfo data)
        {
            Console.ForegroundColor = ConsoleColor.White;
            Console.WriteLine($"{data.OverflowPacketChannel} {data.OverflowPacketSizeBytes} {data.PacketQueueCurrentSizeBytes} {data.PacketQueueMaxSizeBytes}");
        }

        private void OnPeerConnectionRequest(ref OnIncomingConnectionRequestInfo data)
        {
            if (isServer)
            {
                var queuedData = data;
                queuedActions.Enqueue(new Action(() =>
                {
                    OnConnectionRequest(queuedData.RemoteUserId);
                }));
            }
            else
            {
                CloseConnection(data.RemoteUserId);
            }
        }

        protected void AcceptConnection(ProductUserId remoteUserId)
        {
            var acceptConnectionOptions = new AcceptConnectionOptions
            {
                LocalUserId = EpicApplication.Instance.Authentication.ProductUserId,
                RemoteUserId = remoteUserId,
                SocketId = SRMP_SOCKETID
            };
            p2PInterface.AcceptConnection(ref acceptConnectionOptions);
        }

        protected void CloseConnection(ProductUserId remoteUserId)
        {
            var closeConnectionOptions = new CloseConnectionOptions
            {
                LocalUserId = EpicApplication.Instance.Authentication.ProductUserId,
                RemoteUserId = remoteUserId,
                SocketId = SRMP_SOCKETID
            };
            p2PInterface.CloseConnection(ref closeConnectionOptions);
        }

        public virtual void OnConnectionRequest(ProductUserId remoteUserId)
        {
            
        }
    }
}
