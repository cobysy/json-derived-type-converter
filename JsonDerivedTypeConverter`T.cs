/// <summary>
///     Newtonsoft.Json converter that handles polymorphic deserialization for any type
///     decorated with <c>[JsonDerivedType]</c> attributes (System.Text.Json).
///     <para>
///         Newtonsoft cannot deserialize an interface property without an explicit type resolver.
///         STJ handles this natively via <c>[JsonDerivedType]</c> and needs no converter.
///         This converter bridges the gap: it reads the <c>"$type"</c> string discriminator
///         written by STJ and resolves the correct concrete type by reflecting over the
///         <c>[JsonDerivedType]</c> attributes declared on <typeparamref name="T" />.
///     </para>
///     <para>
///         To add a new derived type, only the <c>[JsonDerivedType]</c> attribute on
///         <typeparamref name="T" /> needs to be updated — no changes are required here.
///     </para>
/// </summary>
/// <typeparam name="T">
///     The base type or interface whose <c>[JsonDerivedType]</c> attributes define the
///     discriminator-to-concrete-type mapping.
/// </typeparam>
public class JsonDerivedTypeConverter<T> : JsonConverter<T>
{
    /// <summary>
    ///     Maps "$type" string value --> concrete CLR type, used during deserialization.
    ///     Example entry: "bcoComment" --> typeof(BcoCommentPayload)
    /// </summary>
    private static readonly Dictionary<string, Type> DiscriminatorToType;

    /// <summary>
    ///     Maps concrete CLR type --> "$type" string value, used during serialization.
    ///     Example entry: typeof(BcoCommentPayload) --> "bcoComment"
    /// </summary>
    private static readonly Dictionary<Type, string> TypeToDiscriminator;

    static JsonDerivedTypeConverter()
    {
        // Read all [JsonDerivedType(typeof(...), "...")] attributes declared on T.
        // Each attribute encodes one discriminator/type pair.
        JsonDerivedTypeAttribute[] attributes =
            typeof(T).GetCustomAttributes(
                    typeof(JsonDerivedTypeAttribute),
                    inherit: false
                )
               .Cast<JsonDerivedTypeAttribute>()
               .ToArray();

        DiscriminatorToType = new Dictionary<string, Type>(capacity: attributes.Length);
        TypeToDiscriminator = new Dictionary<Type, string>(capacity: attributes.Length);

        foreach (JsonDerivedTypeAttribute attribute in attributes)
        {
            var discriminator = (string)attribute.TypeDiscriminator!;

            DiscriminatorToType[key: discriminator] = attribute.DerivedType;
            TypeToDiscriminator[key: attribute.DerivedType] = discriminator;
        }
    }

    /// <inheritdoc />
    public override T ReadJson(
        JsonReader reader,
        Type objectType,
        T existingValue,
        bool hasExistingValue,
        JsonSerializer serializer)
    {
        if (reader.TokenType == JsonToken.Null)
        {
            return default;
        }

        JObject jsonObject = JObject.Load(reader: reader);
        var discriminator = jsonObject[propertyName: "$type"]?.Value<string>();

        // Some sources may return a JSON object with no "$type" discriminator, for example:
        //   { "payloadType": null, "stringFields": [], "numberFields": [], "dateFields": [] }
        // Return default instead of throwing so the caller can handle a missing value gracefully.
        if (string.IsNullOrEmpty(value: discriminator))
        {
            return default;
        }

        if (!DiscriminatorToType.TryGetValue(key: discriminator, out Type concreteType))
        {
            throw new JsonSerializationException(
                $"Unknown {typeof(T).Name} discriminator: '{discriminator}'"
            );
        }

        // A plain serializer (without this converter) is used to avoid infinite recursion.
        var plainSerializer = JsonSerializer.CreateDefault();

        return (T)jsonObject.ToObject(objectType: concreteType, jsonSerializer: plainSerializer)!;
    }

    /// <inheritdoc />
    public override void WriteJson(
        JsonWriter writer,
        T value,
        JsonSerializer serializer)
    {
        // Serialize the concrete type as a JObject, then inject the "$type" discriminator
        // so the JSON is compatible with the STJ [JsonDerivedType] format.
        // A plain serializer (without this converter) is used to avoid infinite recursion.
        var plainSerializer = JsonSerializer.CreateDefault();
        JObject jsonObject = JObject.FromObject(o: value, jsonSerializer: plainSerializer);

        if (!TypeToDiscriminator.TryGetValue(value.GetType(), out string discriminator))
        {
            throw new JsonSerializationException(
                $"Unregistered {typeof(T).Name} type: '{value.GetType().Name}'"
            );
        }

        jsonObject.AddFirst(new JProperty(name: "$type", content: discriminator));
        jsonObject.WriteTo(writer: writer);
    }
}
