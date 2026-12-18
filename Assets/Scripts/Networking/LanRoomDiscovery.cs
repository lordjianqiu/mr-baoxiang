using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Text;
using UnityEngine;

[Serializable]
public sealed class LanRoomAdvertisement
{
    public string roomName;
    public string address;
    public int port;
    public int playerCount;
    public int maxPlayers;
    public string hostName;
}

/// <summary>
/// Small UDP broadcast discovery layer for LAN rooms. It never carries gameplay data.
/// </summary>
public sealed class LanRoomDiscovery : MonoBehaviour
{
    private const int DiscoveryPort = 47777;
    private const string Query = "MR_BAOXIANG_DISCOVER_V1";

    private readonly Dictionary<string, LanRoomAdvertisement> rooms = new();
    private UdpClient hostSocket;
    private UdpClient querySocket;
    private float queryExpiresAt;
    private LanSessionManager session;

    public event Action<LanRoomAdvertisement> RoomReceived;

    private void Update()
    {
        ReceiveHostQueries();
        ReceiveRoomResponses();

        if (querySocket != null && Time.realtimeSinceStartup > queryExpiresAt)
        {
            querySocket.Close();
            querySocket = null;
        }
    }

    public void StartHostResponder(LanSessionManager owner)
    {
        session = owner;
        StopHostResponder();
        try
        {
            hostSocket = new UdpClient();
            hostSocket.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
            hostSocket.Client.Bind(new IPEndPoint(IPAddress.Any, DiscoveryPort));
            hostSocket.Client.Blocking = false;
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[MR Baoxiang] LAN discovery responder unavailable: {exception.Message}");
            StopHostResponder();
        }
    }

    public void StopHostResponder()
    {
        if (hostSocket == null)
            return;
        hostSocket.Close();
        hostSocket = null;
    }

    public void RequestRooms()
    {
        rooms.Clear();
        if (querySocket != null)
            querySocket.Close();

        try
        {
            querySocket = new UdpClient(0) { EnableBroadcast = true };
            querySocket.Client.Blocking = false;
            var bytes = Encoding.UTF8.GetBytes(Query);
            querySocket.Send(bytes, bytes.Length, new IPEndPoint(IPAddress.Broadcast, DiscoveryPort));
            queryExpiresAt = Time.realtimeSinceStartup + 1.5f;
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[MR Baoxiang] LAN room search failed: {exception.Message}");
            if (querySocket != null)
                querySocket.Close();
            querySocket = null;
        }
    }

    private void ReceiveHostQueries()
    {
        if (hostSocket == null || hostSocket.Available <= 0 || session == null)
            return;

        try
        {
            IPEndPoint sender = new(IPAddress.Any, 0);
            var request = hostSocket.Receive(ref sender);
            if (Encoding.UTF8.GetString(request) != Query)
                return;

            var advertisement = session.BuildAdvertisement();
            advertisement.address = sender.Address.ToString();
            var response = Encoding.UTF8.GetBytes(JsonUtility.ToJson(advertisement));
            hostSocket.Send(response, response.Length, sender);
        }
        catch (SocketException)
        {
            // A non-blocking socket can become empty between Available and Receive.
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[MR Baoxiang] LAN discovery response failed: {exception.Message}");
        }
    }

    private void ReceiveRoomResponses()
    {
        if (querySocket == null || querySocket.Available <= 0)
            return;

        try
        {
            IPEndPoint sender = new(IPAddress.Any, 0);
            var bytes = querySocket.Receive(ref sender);
            var advertisement = JsonUtility.FromJson<LanRoomAdvertisement>(Encoding.UTF8.GetString(bytes));
            if (advertisement == null || string.IsNullOrWhiteSpace(advertisement.roomName))
                return;

            if (string.IsNullOrWhiteSpace(advertisement.address))
                advertisement.address = sender.Address.ToString();
            var key = $"{advertisement.address}:{advertisement.port}";
            rooms[key] = advertisement;
            RoomReceived?.Invoke(advertisement);
        }
        catch (SocketException)
        {
            // A non-blocking socket can become empty between Available and Receive.
        }
        catch (Exception exception)
        {
            Debug.LogWarning($"[MR Baoxiang] LAN discovery response parse failed: {exception.Message}");
        }
    }

    private void OnDestroy()
    {
        StopHostResponder();
        if (querySocket != null)
            querySocket.Close();
    }
}
