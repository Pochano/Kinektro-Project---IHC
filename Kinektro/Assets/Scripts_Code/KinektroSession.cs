using System;
using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

internal enum KinektroRole { Unselected, TutorialVr, TutorialPc, GameVr, GamePc }

internal static class KinektroSession
{
    internal static KinektroRole Role { get; private set; }
    internal static IPAddress Peer { get; private set; }

    internal static void Select(KinektroRole role, IPAddress peer = null)
    {
        Role = role;
        Peer = peer;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void Reset() => Select(KinektroRole.Unselected);
}

internal static class KinektroLanLobby
{
    internal const int Port = 6007;
    private const int HandshakeTimeoutMs = 5000;
    private static readonly byte[] Join = Encoding.ASCII.GetBytes("KINEKTRO1 JOIN\n");
    private static readonly byte[] Start = Encoding.ASCII.GetBytes("KINEKTRO1 START\n");

    internal static Task<IPAddress> WaitForPlayer(CancellationToken token) => Task.Run(() =>
    {
        var listener = new TcpListener(IPAddress.Any, Port);
        listener.Start(2);
        try
        {
            using (token.Register(listener.Stop))
            {
                while (true)
                {
                    token.ThrowIfCancellationRequested();
                    using (TcpClient client = listener.AcceptTcpClient())
                    using (token.Register(client.Close))
                    {
                        try
                        {
                            var peer = ((IPEndPoint)client.Client.RemoteEndPoint).Address;
                            var stream = Configure(client);
                            ReadMessage(stream, Join);
                            stream.Write(Start, 0, Start.Length);
                            return peer;
                        }
                        catch (IOException) when (!token.IsCancellationRequested) { }
                    }
                }
            }
        }
        finally
        {
            listener.Stop();
        }
    }, token);

    internal static Task<IPAddress> JoinPlayer(IPAddress host, CancellationToken token) => Task.Run(() =>
    {
        using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
        using (var client = new TcpClient(AddressFamily.InterNetwork))
        using (timeout.Token.Register(client.Close))
        {
            timeout.CancelAfter(HandshakeTimeoutMs);
            client.Connect(host, Port);
            var stream = Configure(client);
            stream.Write(Join, 0, Join.Length);
            ReadMessage(stream, Start);
            return ((IPEndPoint)client.Client.RemoteEndPoint).Address;
        }
    }, token);

    internal static IPAddress LocalLanIpv4Address()
    {
        IPAddress directAddress = null;
        foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
        {
            if (network.OperationalStatus != OperationalStatus.Up || !IsLanAdapter(network))
                continue;

            var properties = network.GetIPProperties();
            foreach (var entry in properties.UnicastAddresses)
            {
                IPAddress address = entry.Address;
                if (!IsUsableIpv4(address)) continue;

                foreach (var gateway in properties.GatewayAddresses)
                {
                    if (IsUsableIpv4(gateway.Address)) return address;
                }

                if (directAddress == null) directAddress = address;
            }
        }
        return directAddress;
    }

    private static bool IsLanAdapter(NetworkInterface network)
    {
        switch (network.NetworkInterfaceType)
        {
            case NetworkInterfaceType.Wireless80211:
            case NetworkInterfaceType.Ethernet:
            case NetworkInterfaceType.GigabitEthernet:
            case NetworkInterfaceType.FastEthernetFx:
            case NetworkInterfaceType.FastEthernetT:
                break;
            default:
                return false;
        }

        string identity = (network.Name + " " + network.Description).ToLowerInvariant();
        return !identity.Contains("virtual") && !identity.Contains("vmware") &&
            !identity.Contains("vethernet") && !identity.Contains("vpn") && !identity.Contains("tap-");
    }

    private static bool IsUsableIpv4(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork || IPAddress.IsLoopback(address) ||
            address.Equals(IPAddress.Any))
            return false;

        byte[] bytes = address.GetAddressBytes();
        return bytes[0] != 169 || bytes[1] != 254;
    }

    private static NetworkStream Configure(TcpClient client)
    {
        client.ReceiveTimeout = HandshakeTimeoutMs;
        client.SendTimeout = HandshakeTimeoutMs;
        return client.GetStream();
    }

    private static void ReadMessage(NetworkStream stream, byte[] expected)
    {
        foreach (byte value in expected)
        {
            if (stream.ReadByte() != value) throw new IOException("Mensaje de conexión inválido.");
        }
    }
}
