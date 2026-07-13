using System.Net;
using System.Net.Sockets;
using System.Text;
using BohemiaServerManager.Core.Abstractions;
using BohemiaServerManager.Core.Entities;
using BohemiaServerManager.Core.Models;

namespace BohemiaServerManager.Infrastructure.Services;

public sealed class SteamServerQueryService : IServerQueryService
{
    private static readonly byte[] InfoRequestPrefix = [0xff, 0xff, 0xff, 0xff, 0x54];
    private static readonly byte[] InfoRequestText = Encoding.ASCII.GetBytes("Source Engine Query\0");

    public async Task<ServerQueryResult> QueryAsync(GameServer server, CancellationToken cancellationToken)
    {
        if (server.QueryPort <= 0)
        {
            return Unavailable;
        }

        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(900));
            using var udp = new UdpClient();
            var endpoint = new IPEndPoint(IPAddress.Loopback, server.QueryPort);

            await udp.SendAsync(BuildInfoRequest(null), endpoint, timeout.Token);
            var response = await udp.ReceiveAsync(timeout.Token);
            if (TryReadChallenge(response.Buffer, out var challenge))
            {
                await udp.SendAsync(BuildInfoRequest(challenge), endpoint, timeout.Token);
                response = await udp.ReceiveAsync(timeout.Token);
            }

            return ParseInfoResponse(response.Buffer) ?? Unavailable;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Unavailable;
        }
        catch (SocketException)
        {
            return Unavailable;
        }
        catch (IOException)
        {
            return Unavailable;
        }
    }

    public static ServerQueryResult? ParseInfoResponse(ReadOnlySpan<byte> buffer)
    {
        if (buffer.Length < 6 || !HasSimpleHeader(buffer) || buffer[4] != 0x49)
        {
            return null;
        }

        var offset = 6; // 4 byte header, response type, protocol.
        var name = ReadNullTerminatedString(buffer, ref offset);
        var map = ReadNullTerminatedString(buffer, ref offset);
        _ = ReadNullTerminatedString(buffer, ref offset); // folder
        _ = ReadNullTerminatedString(buffer, ref offset); // game
        if (offset + 5 > buffer.Length)
        {
            return new ServerQueryResult(true, null, null, string.IsNullOrWhiteSpace(map) ? null : map, string.IsNullOrWhiteSpace(name) ? null : name);
        }

        offset += 2; // app id
        var players = buffer[offset++];
        var maxPlayers = buffer[offset++];
        return new ServerQueryResult(
            true,
            players,
            maxPlayers,
            string.IsNullOrWhiteSpace(map) ? null : map,
            string.IsNullOrWhiteSpace(name) ? null : name);
    }

    private static ServerQueryResult Unavailable => new(false, null, null, null, null);

    private static byte[] BuildInfoRequest(int? challenge)
    {
        var challengeLength = challenge is null ? 0 : 4;
        var buffer = new byte[InfoRequestPrefix.Length + InfoRequestText.Length + challengeLength];
        InfoRequestPrefix.CopyTo(buffer, 0);
        InfoRequestText.CopyTo(buffer, InfoRequestPrefix.Length);
        if (challenge is not null)
        {
            BitConverter.GetBytes(challenge.Value).CopyTo(buffer, InfoRequestPrefix.Length + InfoRequestText.Length);
        }

        return buffer;
    }

    private static bool TryReadChallenge(ReadOnlySpan<byte> buffer, out int challenge)
    {
        challenge = 0;
        if (buffer.Length < 9 || !HasSimpleHeader(buffer) || buffer[4] != 0x41)
        {
            return false;
        }

        challenge = BitConverter.ToInt32(buffer[5..9]);
        return true;
    }

    private static bool HasSimpleHeader(ReadOnlySpan<byte> buffer) =>
        buffer.Length >= 5
        && buffer[0] == 0xff
        && buffer[1] == 0xff
        && buffer[2] == 0xff
        && buffer[3] == 0xff;

    private static string ReadNullTerminatedString(ReadOnlySpan<byte> buffer, ref int offset)
    {
        if (offset >= buffer.Length)
        {
            return "";
        }

        var start = offset;
        while (offset < buffer.Length && buffer[offset] != 0)
        {
            offset++;
        }

        var value = Encoding.UTF8.GetString(buffer[start..offset]);
        if (offset < buffer.Length)
        {
            offset++;
        }

        return value;
    }
}
