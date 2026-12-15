// Hex3lune's WitchWare. AGPL-3.0, see Liftoff-Dev/NOTICE.txt.
using System;

// A point-to-point game adapter, never a general purpose IP tunnel.
// Only the ORB payload crosses the transport. Never accept peer-supplied IP headers.
internal sealed class VirtualLanPackets {
    const int Ip = 20, Udp = 8, Head = Ip + Udp;
    const int OrbHead = 36, OrbMac = 32, Min = OrbHead + OrbMac, Max = Min + 4096;
    const int Port = 47015, Protocol = 17;
    readonly byte[] local, remote;
    readonly int role;

    public VirtualLanPackets(string profile, int role, int subnet) {
        if(!String.Equals(profile, "orbitals", StringComparison.Ordinal))
            throw new ArgumentException("Unsupported game profile.", "profile");
        if(role != 1 && role != 2) throw new ArgumentOutOfRangeException("role");
        if(subnet < 0 || subnet > 16383) throw new ArgumentOutOfRangeException("subnet");
        this.role = role;
        local = Address(subnet, role);
        remote = Address(subnet, 3 - role);
    }

    static byte[] Address(int subnet, int player) {
        return new byte[] { 10, 221, (byte)(subnet >> 6), (byte)(((subnet & 63) << 2) + player) };
    }

    public byte[] Local  { get { return (byte[])local.Clone(); } }
    public byte[] Remote { get { return (byte[])remote.Clone(); } }

    static bool Matches(byte[] packet, int pos, byte[] addr) {
        return packet[pos] == addr[0] && packet[pos+1] == addr[1]
            && packet[pos+2] == addr[2] && packet[pos+3] == addr[3];
    }

    // Only structural checks here. lan_link.c verifies the original MAC,
    // sender, echo, sequence, and session state with the game's own key.
    static bool Orb(byte[] packet, int pos, int player) {
        int n = packet.Length - pos - Min;
        if(n < 0 || n > Max - Min || packet[pos] != 'O' || packet[pos+1] != 'R'
            || packet[pos+2] != 'B' || packet[pos+3] != 2 || packet[pos+5] != player
            || (packet[pos+6] | (packet[pos+7] << 8)) != n) return false;
        switch(packet[pos+4]) {
            case 1: case 2: case 4: case 6: return n == 0;
            case 3: return true;
            case 5: return n == 12;
            default: return false;
        }
    }

    static int Read16(byte[] b, int i) {
        return (b[i] << 8) | b[i+1];
    }

    static void Write16(byte[] b, int i, int n) {
        b[i] = (byte)(n >> 8);
        b[i+1] = (byte)(n & 255);
    }

    // Internet checksum, before one's complement. Maximum length is 4192.
    static int Sum(byte[] b, int start, int count, int initial) {
        int end = start + count, total = initial, i = start;
        for(; i + 1 < end; i += 2) total += Read16(b, i);
        if(i < end) total += b[i] << 8;
        while(total > 65535) total = (total & 65535) + (total >> 16);
        return total;
    }

    static int Pseudo(byte[] b) {
        return Sum(b, 12, 8, Protocol + b.Length - Ip);
    }

    public byte[] Outbound(byte[] fullIp) {
        if(fullIp == null || fullIp.Length < Head + Min || fullIp.Length > Head + Max
            || fullIp[0] != 0x45 || Read16(fullIp, 2) != fullIp.Length
            || (Read16(fullIp, 6) & 0xBFFF) != 0 // reserved, MF or any fragment offset
            || fullIp[8] == 0 || fullIp[9] != Protocol
            || !Matches(fullIp, 12, local) || !Matches(fullIp, 16, remote)
            || Read16(fullIp, Ip) != Port || Read16(fullIp, Ip+2) != Port
            || Read16(fullIp, Ip+4) != fullIp.Length - Ip
            || !Orb(fullIp, Head, role)) return null;

        // Windows TX offload may leave an empty checksum or the folded UDP
        // pseudo-header seed. These exceptions apply only to local output.
        if(Read16(fullIp, 10) != 0 && Sum(fullIp, 0, Ip, 0) != 65535) return null;
        int check = Read16(fullIp, Ip+6), seed = Pseudo(fullIp);
        if(check != 0 && check != seed && Sum(fullIp, Ip, fullIp.Length - Ip, seed) != 65535)
            return null;

        byte[] payload = new byte[fullIp.Length - Head];
        Buffer.BlockCopy(fullIp, Head, payload, 0, payload.Length);
        return payload;
    }

    public byte[] Inbound(byte[] payload) {
        if(payload == null || !Orb(payload, 0, 3 - role)) return null;
        byte[] b = new byte[Head + payload.Length];
        b[0] = 0x45;
        Write16(b, 2, b.Length);
        Write16(b, 6, 0x4000); // DF, atomic datagram
        b[8] = 64;
        b[9] = Protocol;
        Buffer.BlockCopy(remote, 0, b, 12, 4);
        Buffer.BlockCopy(local, 0, b, 16, 4);
        Write16(b, 10, 65535 - Sum(b, 0, Ip, 0));
        Write16(b, Ip, Port);
        Write16(b, Ip+2, Port);
        Write16(b, Ip+4, b.Length - Ip);
        Buffer.BlockCopy(payload, 0, b, Head, payload.Length);
        int check = 65535 - Sum(b, Ip, b.Length - Ip, Pseudo(b));
        Write16(b, Ip+6, check == 0 ? 65535 : check);
        return b;
    }
}
