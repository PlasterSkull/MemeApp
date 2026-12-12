using MessagePack;

namespace MemeApp.Users.Contracts;

public sealed partial class MemeUserIdMessagePackFormatter<TWriteBuffer, TReadBuffer>
    : IMessagePackFormatter<TWriteBuffer, TReadBuffer, MemeUserId>
{
    public void Initialize(MessagePackFormatterResolver resolver)
    {
    }

    public void Serialize(ref TWriteBuffer buffer, ref SerializeState state, MemeUserId value) =>
        buffer.WriteInt64(value.Value);

    public void Deserialize(ref TReadBuffer buffer, ref DeserializeState state, ref MemeUserId value) =>
        value = new MemeUserId(buffer.ReadInt64());
}
