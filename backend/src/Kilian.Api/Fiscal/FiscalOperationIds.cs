using System.Security.Cryptography;
using System.Text;

namespace Kilian.Api.Fiscal;

/// <summary>
/// The <c>x-operation-id</c>s of the extra requests of a receipt in late mode (research R6, data-model <c>FiscalRequests</c>): <c>UUIDv5(transactionId, "lookup")</c> and
/// <c>UUIDv5(transactionId, "late")</c>, RFC 4122 name-based with the transaction id as the namespace. They are deterministic, so two hosts that create the request at the same time
/// insert the same primary key and the second one finds the first.
/// </summary>
public static class FiscalOperationIds
{
    public static Guid Lookup(Guid transactionId) => V5(transactionId, "lookup");

    public static Guid Late(Guid transactionId) => V5(transactionId, "late");

    /// <summary>The operation id of a request mode other than <see cref="FiscalRequestMode.Normal"/> (the normal one is the transaction id itself).</summary>
    public static Guid Of(Guid transactionId, FiscalRequestMode mode) => mode switch
    {
        FiscalRequestMode.Lookup => Lookup(transactionId),
        FiscalRequestMode.Late => Late(transactionId),
        _ => transactionId,
    };

    /// <summary>RFC 4122 version 5 UUID of <paramref name="name"/> in the namespace <paramref name="ns"/>.</summary>
    public static Guid V5(Guid ns, string name)
    {
        var bytes = ns.ToByteArray(bigEndian: true).Concat(Encoding.UTF8.GetBytes(name)).ToArray();
        var hash = SHA1.HashData(bytes);
        var uuid = hash[..16];
        uuid[6] = (byte)((uuid[6] & 0x0F) | 0x50);
        uuid[8] = (byte)((uuid[8] & 0x3F) | 0x80);
        return new Guid(uuid, bigEndian: true);
    }
}
