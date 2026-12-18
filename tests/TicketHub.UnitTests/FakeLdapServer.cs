using System.Net;
using System.Net.Sockets;
using System.Text;

namespace TicketHub.UnitTests;

/// <summary>
/// Một máy chủ LDAP giả đủ nhỏ để test chạy được mà không cần Docker: nghe trên cổng ngẫu nhiên của máy này, nói giao thức LDAP thật (BER qua TCP)
/// nên chính thư viện Novell.Directory.Ldap của dự án là bên gọi. Hỗ trợ bind đơn giản, tìm kiếm (phạm vi gốc và cây con, bộ lọc bằng nhau)
/// và từ chối StartTLS. Ghi lại mọi bind và tìm kiếm để test kiểm tra cả những gì API ĐÃ GỬI đi, không chỉ kết quả.
/// </summary>
public sealed class FakeLdapServer : IDisposable
{
    private const byte SequenceTag = 0x30;
    private const byte SetTag = 0x31;
    private const byte IntegerTag = 0x02;
    private const byte OctetStringTag = 0x04;
    private const byte EnumeratedTag = 0x0A;
    private const byte BindRequestTag = 0x60;
    private const byte BindResponseTag = 0x61;
    private const byte SearchRequestTag = 0x63;
    private const byte SearchEntryTag = 0x64;
    private const byte SearchDoneTag = 0x65;
    private const byte ExtendedRequestTag = 0x77;
    private const byte ExtendedResponseTag = 0x78;
    private const byte EqualityFilterTag = 0xA3;
    private const byte SimplePasswordTag = 0x80;

    private const int Success = 0;
    private const int ProtocolError = 2;
    private const int NoSuchObject = 32;
    private const int InvalidCredentials = 49;
    private const int ScopeBase = 0;
    private const int ScopeSubtree = 2;
    private const string NoAttributesRequest = "1.1";

    private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Entry> _entries = [];
    private readonly List<string> _binds = [];
    private readonly List<string> _searches = [];
    private readonly object _gate = new();
    private int _connectionCount;
    private int _disposed;

    public FakeLdapServer()
    {
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = Task.Run(AcceptLoopAsync);
    }

    public int Port { get; }

    /// <summary>Nhận tìm kiếm rồi im lặng: dựng tình huống thư mục treo để thử thời gian chờ.</summary>
    public bool HangOnSearch { get; set; }

    /// <summary>Nhận bind rồi im lặng.</summary>
    public bool HangOnBind { get; set; }

    /// <summary>Nhận kết nối TCP rồi đóng ngay, không nói gì.</summary>
    public bool DropConnections { get; set; }

    public int ConnectionCount => Volatile.Read(ref _connectionCount);

    /// <summary>Mỗi lần bind (kể cả bind thất bại) ghi một dòng là DN được gửi lên. Bind ẩn danh không ghi.</summary>
    public IReadOnlyList<string> Binds
    {
        get
        {
            lock (_gate)
            {
                return [.. _binds];
            }
        }
    }

    /// <summary>Mỗi tìm kiếm ghi "gốc|phạm vi|bộ lọc", bộ lọc dạng "eq:thuộc tính=giá trị" (giá trị là phần máy chủ nhận được sau khi bỏ thoát ký tự).</summary>
    public IReadOnlyList<string> Searches
    {
        get
        {
            lock (_gate)
            {
                return [.. _searches];
            }
        }
    }

    public FakeLdapServer AddEntry(string dn, string? password, params (string Attribute, string Value)[] attributes)
    {
        var entry = new Entry(dn, password);

        foreach ((string attribute, string value) in attributes)
        {
            AddValue(entry, attribute, Encoding.UTF8.GetBytes(value));
        }

        lock (_gate)
        {
            _entries.Add(entry);
        }

        return this;
    }

    public FakeLdapServer AddValue(string dn, string attribute, string value) => AddBytes(dn, attribute, Encoding.UTF8.GetBytes(value));

    public FakeLdapServer AddBytes(string dn, string attribute, byte[] value)
    {
        lock (_gate)
        {
            AddValue(_entries.Single(entry => entry.Dn.Equals(dn, StringComparison.OrdinalIgnoreCase)), attribute, value);
        }

        return this;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        _stop.Cancel();
        _listener.Stop();
        _stop.Dispose();
    }

    private static void AddValue(Entry entry, string attribute, byte[] value)
    {
        if (!entry.Attributes.TryGetValue(attribute, out List<byte[]>? values))
        {
            values = [];
            entry.Attributes[attribute] = values;
        }

        values.Add(value);
    }

    private async Task AcceptLoopAsync()
    {
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                Interlocked.Increment(ref _connectionCount);
                _ = Task.Run(() => HandleConnectionAsync(client));
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException or SocketException)
        {
            // Máy chủ đang tắt.
        }
    }

    private async Task HandleConnectionAsync(TcpClient client)
    {
        using (client)
        {
            if (DropConnections)
            {
                return;
            }

            try
            {
                NetworkStream stream = client.GetStream();

                while (!_stop.IsCancellationRequested)
                {
                    byte[]? message = await ReadMessageAsync(stream, _stop.Token);

                    if (message is null || !await HandleMessageAsync(stream, message, _stop.Token))
                    {
                        return;
                    }
                }
            }
            catch (Exception exception) when (exception is IOException or OperationCanceledException or ObjectDisposedException or SocketException)
            {
                // Client đóng kết nối hoặc máy chủ đang tắt.
            }
        }
    }

    /// <summary>Trả false khi client xin ngắt kết nối (Unbind).</summary>
    private async Task<bool> HandleMessageAsync(NetworkStream stream, byte[] message, CancellationToken cancellationToken)
    {
        var reader = new Ber(message);
        int messageId = reader.ReadInteger();

        switch (reader.PeekTag())
        {
            case BindRequestTag:
                byte[] bindResponse = BindResponse(reader.ReadTlv().Content);

                if (HangOnBind)
                {
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                }

                await SendAsync(stream, messageId, bindResponse, cancellationToken);

                return true;
            case SearchRequestTag:
                await HandleSearchAsync(stream, messageId, reader.ReadTlv().Content, cancellationToken);

                return true;
            case ExtendedRequestTag:
                // StartTLS: từ chối, như máy chủ không cấu hình chứng chỉ.
                await SendAsync(stream, messageId, Result(ExtendedResponseTag, ProtocolError), cancellationToken);

                return true;
            default:
                // Unbind (client xin ngắt kết nối) hoặc loại yêu cầu không hỗ trợ: đóng kết nối.
                return false;
        }
    }

    private byte[] BindResponse(byte[] request)
    {
        var reader = new Ber(request);
        reader.ReadInteger();
        string name = reader.ReadString();
        string password = Encoding.UTF8.GetString(reader.ReadTlv().Content);

        if (name.Length == 0 && password.Length == 0)
        {
            return Result(BindResponseTag, Success);
        }

        Entry? entry;

        lock (_gate)
        {
            _binds.Add(name);
            entry = _entries.FirstOrDefault(candidate => candidate.Dn.Equals(name, StringComparison.OrdinalIgnoreCase));
        }

        return Result(BindResponseTag, entry?.Password is not null && entry.Password == password ? Success : InvalidCredentials);
    }

    private async Task HandleSearchAsync(NetworkStream stream, int messageId, byte[] request, CancellationToken cancellationToken)
    {
        var reader = new Ber(request);
        string baseDn = reader.ReadString();
        int scope = reader.ReadInteger();
        reader.ReadInteger();
        reader.ReadInteger();
        reader.ReadInteger();
        reader.ReadTlv();
        (byte filterTag, byte[] filterContent) = reader.ReadTlv();
        var attributeReader = new Ber(reader.ReadTlv().Content);
        List<string> requested = [];

        while (!attributeReader.AtEnd)
        {
            requested.Add(attributeReader.ReadString());
        }

        (string? attribute, string? value) = ReadEquality(filterTag, filterContent);
        string filterText = attribute is null ? $"unsupported:0x{filterTag:X2}" : $"eq:{attribute}={value}";

        lock (_gate)
        {
            _searches.Add($"{baseDn}|{scope}|{filterText}");
        }

        if (HangOnSearch)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }

        List<Entry> found;
        int code = Success;

        lock (_gate)
        {
            if (scope == ScopeBase && !_entries.Any(entry => entry.Dn.Equals(baseDn, StringComparison.OrdinalIgnoreCase)))
            {
                code = NoSuchObject;
            }

            found = [.. _entries.Where(entry => InScope(entry, baseDn, scope) && Matches(entry, attribute, value))];
        }

        foreach (Entry entry in found)
        {
            await SendAsync(stream, messageId, SearchEntry(entry, requested), cancellationToken);
        }

        // Như OpenLDAP: "no such object" kèm matchedDN là phần tổ tiên gần nhất còn tồn tại.
        string matchedDn = code == NoSuchObject && baseDn.Contains(',') ? baseDn[(baseDn.IndexOf(',') + 1)..] : string.Empty;
        await SendAsync(stream, messageId, Result(SearchDoneTag, code, matchedDn), cancellationToken);
    }

    private static (string? Attribute, string? Value) ReadEquality(byte filterTag, byte[] content)
    {
        if (filterTag != EqualityFilterTag)
        {
            return (null, null);
        }

        var reader = new Ber(content);

        return (reader.ReadString(), reader.ReadString());
    }

    private static bool InScope(Entry entry, string baseDn, int scope) =>
        scope == ScopeBase
            ? entry.Dn.Equals(baseDn, StringComparison.OrdinalIgnoreCase)
            : scope == ScopeSubtree && (entry.Dn.Equals(baseDn, StringComparison.OrdinalIgnoreCase) || entry.Dn.EndsWith("," + baseDn, StringComparison.OrdinalIgnoreCase));

    private static bool Matches(Entry entry, string? attribute, string? value) =>
        attribute is not null
        && entry.Attributes.TryGetValue(attribute, out List<byte[]>? values)
        && values.Any(candidate => Encoding.UTF8.GetString(candidate).Equals(value, StringComparison.OrdinalIgnoreCase));

    private static byte[] SearchEntry(Entry entry, List<string> requested)
    {
        bool all = requested.Count == 0;
        List<byte[]> attributes = [];

        foreach (string name in requested.Where(name => name != NoAttributesRequest))
        {
            if (entry.Attributes.TryGetValue(name, out List<byte[]>? values))
            {
                attributes.Add(Tlv(SequenceTag, Octets(name), Tlv(SetTag, [.. values.Select(Octets)])));
            }
        }

        if (all)
        {
            attributes.AddRange(entry.Attributes.Select(pair => Tlv(SequenceTag, Octets(pair.Key), Tlv(SetTag, [.. pair.Value.Select(Octets)]))));
        }

        return Tlv(SearchEntryTag, Octets(entry.Dn), Tlv(SequenceTag, [.. attributes]));
    }

    private static byte[] Result(byte tag, int code, string matchedDn = "") => Tlv(tag, Tlv(EnumeratedTag, [(byte)code]), Octets(matchedDn), Octets(string.Empty));

    private static Task SendAsync(NetworkStream stream, int messageId, byte[] operation, CancellationToken cancellationToken) =>
        stream.WriteAsync(Tlv(SequenceTag, Tlv(IntegerTag, Integer(messageId)), operation), cancellationToken).AsTask();

    /// <summary>
    /// INTEGER của BER: byte có bit cao bật nghĩa là số âm, nên số từ 128 trở lên cần thêm byte 0 đứng đầu. Novell đánh số tin nhắn tăng dần
    /// trong cả tiến trình, nên test chạy đủ lâu thì mã tin nhắn vượt 127 và nếu mã hóa sai thì client không nhận ra câu trả lời và treo.
    /// </summary>
    private static byte[] Integer(int value)
    {
        List<byte> bytes = [];

        do
        {
            bytes.Insert(0, (byte)(value & 0xFF));
            value >>= 8;
        }
        while (value != 0 || (bytes[0] & 0x80) != 0);

        return [.. bytes];
    }

    private static byte[] Octets(string text) => Octets(Encoding.UTF8.GetBytes(text));

    private static byte[] Octets(byte[] bytes) => Tlv(OctetStringTag, bytes);

    private static byte[] Tlv(byte tag, params byte[][] parts)
    {
        byte[] content = [.. parts.SelectMany(part => part)];
        List<byte> bytes = [tag];

        if (content.Length < 0x80)
        {
            bytes.Add((byte)content.Length);
        }
        else
        {
            bytes.Add(0x82);
            bytes.Add((byte)(content.Length >> 8));
            bytes.Add((byte)(content.Length & 0xFF));
        }

        bytes.AddRange(content);

        return [.. bytes];
    }

    /// <summary>Đọc một LDAPMessage (SEQUENCE ngoài cùng) và trả phần ruột. Null khi client đã đóng kết nối.</summary>
    private static async Task<byte[]?> ReadMessageAsync(NetworkStream stream, CancellationToken cancellationToken)
    {
        byte[] header = new byte[2];

        if (!await ReadExactAsync(stream, header, cancellationToken))
        {
            return null;
        }

        int length = header[1];

        if (length >= 0x80)
        {
            byte[] lengthBytes = new byte[length & 0x7F];
            await ReadExactAsync(stream, lengthBytes, cancellationToken);
            length = lengthBytes.Aggregate(0, (current, next) => (current << 8) | next);
        }

        byte[] content = new byte[length];

        return await ReadExactAsync(stream, content, cancellationToken) ? content : null;
    }

    private static async Task<bool> ReadExactAsync(NetworkStream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        int read = 0;

        while (read < buffer.Length)
        {
            int count = await stream.ReadAsync(buffer.AsMemory(read), cancellationToken);

            if (count == 0)
            {
                return false;
            }

            read += count;
        }

        return true;
    }

    private sealed class Entry(string dn, string? password)
    {
        public string Dn { get; } = dn;

        public string? Password { get; } = password;

        public Dictionary<string, List<byte[]>> Attributes { get; } = new(StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Đọc tuần tự các khối BER (tag, độ dài, nội dung) trong một mảng byte.</summary>
    private sealed class Ber(byte[] data)
    {
        private int _position;

        public bool AtEnd => _position >= data.Length;

        public byte PeekTag() => data[_position];

        public (byte Tag, byte[] Content) ReadTlv()
        {
            byte tag = data[_position++];
            int length = data[_position++];

            if (length >= 0x80)
            {
                int lengthBytes = length & 0x7F;
                length = 0;

                for (int index = 0; index < lengthBytes; index++)
                {
                    length = (length << 8) | data[_position++];
                }
            }

            byte[] content = data[_position..(_position + length)];
            _position += length;

            return (tag, content);
        }

        public int ReadInteger()
        {
            byte[] content = ReadTlv().Content;

            return content.Aggregate((content[0] & 0x80) != 0 ? -1 : 0, (current, next) => (current << 8) | next);
        }

        public string ReadString() => Encoding.UTF8.GetString(ReadTlv().Content);
    }
}