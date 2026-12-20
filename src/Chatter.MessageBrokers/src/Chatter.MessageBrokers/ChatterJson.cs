using System;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Threading;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Chatter.MessageBrokers
{
    /// <summary>
    /// Serializes to and deserializes from Chatter's brokered-message wire format.
    /// </summary>
    public static class ChatterJson
    {
        // The capability is public; the configuration that backs it is not. Options is internal, so
        // it appears in no public signature — pinned by MustKeepTheSerializerConfigurationOffThePublicSurface.
        // The seam for custom serialization is an IBrokeredMessageBodyConverter
        // selected by IBodyConverterFactory, keyed by content type — a converter supplies its own
        // JsonSerializerOptions rather than reconfiguring these.
        //
        // Constructed once and reused: STJ documents per-call options construction as a performance
        // cliff, because the type-metadata cache is keyed to the options instance. MakeReadOnly() is
        // applied at construction so that a serialization site inside this trust boundary cannot
        // reconfigure the shared instance and silently change the wire-parity contract documented on
        // the settings below for every message the process sends or receives.
        //
        // Two option sets share every setting below and differ only in their type-info resolver. Which one
        // applies is decided by System.Text.Json's own feature switch, so a Native AOT or trimmed publish,
        // where reflection-based serialization is off by default, never reaches the reflection resolver and
        // the trimmer removes it.
        internal static JsonSerializerOptions Options
            => JsonSerializer.IsReflectionEnabledByDefault ? ReflectionDefaults.Options : SourceGenerated.Options;

        private static readonly SourceGeneratedResolverChain _sourceGeneratedResolvers = new SourceGeneratedResolverChain();

        /// <summary>
        /// Adds source-generated type metadata for message types this library does not know, for use when
        /// reflection-based serialization is disabled, as it is under Native AOT. Each body type a Receiver
        /// or sender handles must be declared on a <see cref="JsonSerializerContext"/> added here.
        /// </summary>
        internal static void AddTypeInfoResolver(IJsonTypeInfoResolver resolver)
            => _sourceGeneratedResolvers.Add(resolver ?? throw new ArgumentNullException(nameof(resolver)));

        /// <summary>
        /// <see langword="true"/> when at least one resolver was added through <see cref="AddTypeInfoResolver"/>.
        /// </summary>
        internal static bool HasConsumerTypeInfoResolver => _sourceGeneratedResolvers.HasConsumerResolver;

        /// <summary>Returns the metadata for <paramref name="type"/> from the active option set.</summary>
        internal static JsonTypeInfo TypeInfo(Type type) => Options.GetTypeInfo(type);

        /// <summary>Returns the metadata for <typeparamref name="T"/> from the active option set.</summary>
        internal static JsonTypeInfo<T> TypeInfo<T>() => TypeInfoCache<T>.Value ??= (JsonTypeInfo<T>)Options.GetTypeInfo(typeof(T));

        // GetTypeInfo costs a dictionary lookup per call; JsonSerializer's options overloads skip it with their own
        // last-type cache. The option set is fixed for the process, so the first result holds. A failed lookup
        // throws and is not cached, so a resolver added later still applies.
        private static class TypeInfoCache<T>
        {
            internal static JsonTypeInfo<T> Value;
        }

        /// <summary>
        /// Serializes <paramref name="value"/> to Chatter's brokered-message wire format, writing the
        /// members of <typeparamref name="TValue"/> as declared by the caller.
        /// </summary>
        public static string Serialize<TValue>(TValue value)
            => JsonSerializer.Serialize(value, TypeInfo<TValue>());

        /// <summary>
        /// Deserializes <paramref name="json"/> from Chatter's brokered-message wire format into a
        /// <typeparamref name="TValue"/>, applying the read-leniency parity documented below.
        /// </summary>
        public static TValue Deserialize<TValue>(string json)
            => JsonSerializer.Deserialize(json, TypeInfo<TValue>());

        private static class ReflectionDefaults
        {
            [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "Reached only when JsonSerializer.IsReflectionEnabledByDefault is true, which a trimmed or Native AOT publish turns off.")]
            [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Reached only when JsonSerializer.IsReflectionEnabledByDefault is true, which a trimmed or Native AOT publish turns off.")]
            internal static readonly JsonSerializerOptions Options = CreateOptions(new DefaultJsonTypeInfoResolver
            {
                Modifiers = { EnableNonPublicSetters, EnableNonPublicParameterlessConstructor }
            });
        }

        private static class SourceGenerated
        {
            internal static readonly JsonSerializerOptions Options = CreateOptions(_sourceGeneratedResolvers);
        }

        /// <summary>
        /// Builds an option set with Chatter's wire settings over <paramref name="typeInfoResolver"/>. Exposed to
        /// this assembly's tests so the source-generated set can be exercised without a Native AOT publish.
        /// </summary>
        internal static JsonSerializerOptions CreateSourceGeneratedOptions(params IJsonTypeInfoResolver[] consumerResolvers)
        {
            var chain = new SourceGeneratedResolverChain();
            foreach (var resolver in consumerResolvers)
            {
                chain.Add(resolver);
            }

            return CreateOptions(chain);
        }

        private static JsonSerializerOptions CreateOptions(IJsonTypeInfoResolver typeInfoResolver)
        {
            var options = new JsonSerializerOptions
            {
                // ChatterJsonEncoder is intentional: it preserves byte-for-byte wire compatibility with
                // the prior Newtonsoft.Json serialization, which emits +, <, >, &, ', /, and ALL
                // non-ASCII characters — including astral/supplementary-plane scalars such as emoji
                // (e.g. éü😀, U+1F600) — as their literal UTF-8 bytes rather than \uXXXX escapes.
                // UnsafeRelaxedJsonEscaping alone is NOT sufficient: it surrogate-escapes astral scalars
                // (😀 -> 😀), breaking parity. ChatterJsonEncoder decorates it to force all
                // non-ASCII literal while keeping its ASCII relaxation and structural escapes (", \, C0
                // controls). This is a cross-version interop contract: persisted outbox rows and rolling
                // deploys must round-trip identically across the Newtonsoft and STJ serializers. Parity
                // is gated by the WhenSerializingRiskyCharacters parity test.
                //
                // OUT OF CONTRACT: raw C0 control characters (U+0000–U+001F). The inner encoder
                // (UnsafeRelaxedJsonEscaping) emits JSON-standard short escapes (\n, \t, \r, etc.)
                // for the shortcut controls and \uXXXX for the remaining non-shortcut C0 scalars;
                // Newtonsoft's exact mapping differs for some of those non-shortcut scalars. Neither
                // form appears in real brokered-message content.
                // Ref: https://learn.microsoft.com/en-us/dotnet/standard/serialization/system-text-json/character-encoding
                Encoder = ChatterJsonEncoder.Shared,

                // PascalCase property names (no NamingPolicy set) — matches Newtonsoft default.
                // WriteIndented = false (compact) — matches Newtonsoft default.

                // Newtonsoft's default object deserialization matches property names case-insensitively;
                // System.Text.Json defaults this to false. Without it, camelCase inbound bodies
                // (e.g. {"name":"abc","value":42}) silently deserialize to defaults, dropping data.
                // Read-path only — does NOT affect serialized output, so wire-output parity is preserved.
                PropertyNameCaseInsensitive = true,

                // Newtonsoft's JsonConvert serializes/deserializes public FIELDS by default;
                // System.Text.Json defaults IncludeFields to false, so a contract exposing public
                // fields (e.g. class Event { public string Name; }) would serialize as {} and
                // deserialize to defaults, silently dropping data. Enabling this restores
                // Newtonsoft-compatible field handling on BOTH read and write paths. Public fields
                // serialize by their PascalCase declared name (no NamingPolicy set), so wire-output
                // parity with the prior Newtonsoft serialization is preserved.
                IncludeFields = true,

                // Newtonsoft populated EXISTING initialized getter-only collections/objects through
                // the getter — a contract exposing `public List<Item> Items { get; } = new();` had its
                // inbound array values added INTO the already-constructed instance. System.Text.Json
                // defaults object-creation handling to Replace and (since the member has no setter)
                // the EnableNonPublicSetters modifier skips it, so such DTOs arrive with an EMPTY
                // collection, silently dropping data on both JsonBodyConverter and JsonUnicodeBodyConverter.
                // Populate makes STJ add into the existing initialized instance instead of replacing it,
                // restoring Newtonsoft's behavior. DESERIALIZE-side only — it does NOT change serialized
                // wire bytes, so golden byte-parity tests stay byte-identical. .NET 8+ API.
                PreferredObjectCreationHandling = System.Text.Json.Serialization.JsonObjectCreationHandling.Populate,

                // ---- Newtonsoft read-leniency parity ----
                // The following three options restore deserialize-side leniencies that Newtonsoft's
                // default JsonConvert tolerated but System.Text.Json tightened to throw. They are all
                // READ-path only and MUST NOT change serialized wire bytes (golden byte-parity tests
                // stay byte-identical); they exist so existing producers' messages keep deserializing.

                // Newtonsoft coerced quoted numeric values (e.g. {"RetryCount":"3"}) into int/long DTO
                // properties; STJ defaults strict and throws JsonException. AllowReadingFromString is
                // READ-only — it does NOT serialize numbers as strings (no WriteAsString), so wire
                // output is unchanged.
                NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowReadingFromString,

                // Newtonsoft tolerated trailing commas (e.g. {"Name":"abc",}); STJ defaults false and
                // throws. Read-path only; serialize never emits trailing commas.
                AllowTrailingCommas = true,

                // Newtonsoft tolerated // line and /* block */ comments in inbound JSON; STJ defaults
                // Disallow and throws. Skip ignores them on read; serialize never emits comments.
                ReadCommentHandling = System.Text.Json.JsonCommentHandling.Skip,

                // Newtonsoft populated NON-PUBLIC property setters (private/protected/internal) by
                // default — common for immutable command/event DTOs declared as
                // `public string Name { get; private set; }`. System.Text.Json only binds PUBLIC
                // setters or constructor parameters, so such contracts now silently deserialize to
                // defaults (or fail) on the shared read path. EnableNonPublicSetters restores the
                // Newtonsoft default via a contract-model modifier (see below). DESERIALIZE-side only
                // (wires JsonPropertyInfo.Set, never Get), so serialized wire bytes are unchanged and
                // golden byte-parity tests stay byte-identical.
                // EnableNonPublicParameterlessConstructor is registered AFTER EnableNonPublicSetters
                // (modifier order = run order). Newtonsoft instantiated a DTO whose ONLY default
                // constructor is non-public (e.g. `class Event { private Event() {} ... }`) and then
                // populated its setters; STJ's JsonSerializer.Deserialize<T> cannot create such an
                // instance (no public parameterless ctor, no [JsonConstructor]), so the
                // EnableNonPublicSetters modifier above is never even reached and inbound bodies fail.
                // This companion modifier wires JsonTypeInfo.CreateObject to invoke the non-public
                // parameterless ctor — restoring Newtonsoft's instantiation so the setter modifier can
                // then populate the private members. DESERIALIZE-side only; no serialize/wire change.
                TypeInfoResolver = typeInfoResolver,

                // MaterializingObjectConverter restores CLR-type fidelity at every object-typed READ position
                // (message-context values, RoutingSlip.Attachments values, any DTO `object` member): STJ would
                // otherwise surface a raw JsonElement, whereas Newtonsoft's untyped read produced string/long/
                // double/bool/DateTime and nested Dictionary<string,object>/List<object>. It only intercepts
                // typeToConvert == typeof(object) (RoutingSlip.Route/Visited are IList<RoutingStep> — typed, NOT
                // object — so untouched). Its Write path is a non-reentrant runtime-typed pass-through, so wire
                // output stays byte-identical (golden parity preserved).
                //
                // NumericWriteStringReadEnumConverter restores Newtonsoft read-leniency for enum DTO properties:
                // Newtonsoft's default read accepted BOTH the enum NAME (e.g. {"Status":"Booked"}) and its number,
                // whereas STJ (with no enum converter) reads numbers ONLY and throws on a name. This factory reads
                // names (case-insensitively) AND numbers, while WRITING the numeric value — Newtonsoft's default
                // and STJ's default both write enums as numbers — so wire-output byte parity is preserved.
                //
                // NewtonsoftLenientBooleanConverter restores Newtonsoft read-leniency for bool/bool? DTO members
                // (sibling to the enum converter; part of the "Newtonsoft read-leniency parity" group above):
                // Newtonsoft's default read coerced a QUOTED boolean (e.g. {"Enabled":"true"}) into a bool, whereas
                // STJ's AllowReadingFromString covers quoted NUMBERS only and throws on a quoted bool. This factory
                // reads "true"/"false" (case-insensitively), the integer-string forms "1"/"0", and a bare numeric
                // 1/0, while WRITING the real boolean token (WriteBooleanValue) so wire-output byte parity is
                // preserved. It fires ONLY for strongly-typed bool/bool? members — a boolean at an object-typed
                // position is owned by MaterializingObjectConverter (typeof(object) only), so a quoted "true" at an
                // object position stays a string per Newtonsoft untyped-read parity.
                Converters =
                {
                    new MaterializingObjectConverter(),
                    new NumericWriteStringReadEnumConverter(),
                    new NewtonsoftLenientBooleanConverter(),
                },
            };

            options.MakeReadOnly();

            return options;
        }

        // Contract-model modifier: for any property STJ left unsettable on deserialize
        // (Set == null — i.e. no public setter and no [JsonInclude]-forced setter) whose
        // underlying CLR member nonetheless exposes a NON-PUBLIC setter, wire Set to invoke
        // that setter via reflection. This restores Newtonsoft's default private-setter binding
        // globally for ALL body/context deserialization through ChatterJson.Options.
        //
        // No-op (and MUST stay a no-op) for:
        //   - properties with a public setter — STJ already set Set (skipped: Set != null)
        //   - [JsonInclude] members (e.g. RoutingSlip.Route/Attachments/Visited with internal/
        //     private setters) — STJ already set Set for them (skipped: Set != null)
        //   - constructor-parameter-bound members on [JsonConstructor] types (RoutingSlip,
        //     RoutingStep, OutboundBrokeredMessage) and records — these expose NO setter
        //     (GetSetMethod(nonPublic: true) == null), so ctor binding is untouched
        //   - fields (IncludeFields) — AttributeProvider is a FieldInfo, not PropertyInfo
        [RequiresUnreferencedCode("Sets non-public properties through PropertyInfo.SetValue.")]
        private static void EnableNonPublicSetters(JsonTypeInfo typeInfo)
        {
            if (typeInfo.Kind != JsonTypeInfoKind.Object)
            {
                return;
            }

            foreach (var property in typeInfo.Properties)
            {
                if (property.Set is not null)
                {
                    // STJ already found a bindable setter (public or [JsonInclude]-forced).
                    continue;
                }

                if (property.AttributeProvider is not PropertyInfo propertyInfo)
                {
                    // Fields and synthesized members are not non-public-setter properties.
                    continue;
                }

                var setMethod = propertyInfo.GetSetMethod(nonPublic: true);
                if (setMethod is null)
                {
                    // No CLR setter at all (get-only / ctor-bound) — leave to ctor binding.
                    continue;
                }

                property.Set = (obj, value) => propertyInfo.SetValue(obj, value);
            }
        }

        // Contract-model modifier: for an object-kind type that STJ found NO usable creation
        // mechanism for (CreateObject == null — no public parameterless ctor and no
        // [JsonConstructor] parameterized binding) but which nonetheless exposes a NON-PUBLIC
        // parameterless constructor, wire CreateObject to invoke that ctor via reflection. This
        // restores Newtonsoft's default instantiation of DTOs whose only default constructor is
        // private/internal; combined with EnableNonPublicSetters the private members then populate.
        //
        // CRITICAL GATE: this modifier must NEVER override a PARAMETERIZED construction path. STJ
        // leaves CreateObject == null NOT ONLY for types it cannot construct, but ALSO for types it
        // constructs via a PARAMETERIZED constructor — those use an INTERNAL parameterized-creation
        // delegate, not the public CreateObject. So a DTO with a parameterized [JsonConstructor] (or
        // constructor-bound get-only members) PLUS a private parameterless ctor would otherwise be
        // hijacked here: we would find the private parameterless ctor and install it as CreateObject,
        // making STJ bypass the parameterized constructor and leave get-only ctor-bound properties at
        // defaults. The gates below ensure we install ONLY when the type genuinely has NO other
        // creation path. FAIL-SAFE: when uncertain whether STJ is using a parameterized ctor, do NOT
        // install — the private-parameterless-only DTO is the SOLE case we must enable.
        //
        // No-op (and MUST stay a no-op) for:
        //   - types with a public parameterless ctor — STJ already set CreateObject (skipped:
        //     CreateObject != null)
        //   - types annotated with [JsonConstructor] on ANY constructor (parameterized or not) —
        //     STJ owns construction; never override (RoutingSlip, RoutingStep, OutboundBrokeredMessage)
        //   - types using parameterized construction / constructor-bound parameters — STJ binds via
        //     ctor parameters (CreateObject left null for the internal parameterized delegate);
        //     installing the private parameterless ctor would bypass it and drop get-only ctor-bound
        //     members. Records and get-only-ctor-bound DTOs fall here.
        //   - records / types whose only ctor is a required parameterized one — no parameterless ctor
        //     and a parameterized ctor present, so they are not touched (left to ctor binding)
        //   - abstract types / interfaces — Kind != Object OR no instantiable ctor
        [RequiresUnreferencedCode("Finds a non-public constructor through reflection.")]
        private static void EnableNonPublicParameterlessConstructor(JsonTypeInfo typeInfo)
        {
            if (typeInfo.Kind != JsonTypeInfoKind.Object)
            {
                return;
            }

            if (typeInfo.CreateObject is not null)
            {
                // STJ already has a public-ctor creation mechanism.
                return;
            }

            var type = typeInfo.Type;
            if (type.IsAbstract || type.IsInterface)
            {
                return;
            }

            var allConstructors = type.GetConstructors(
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);

            // GATE 1: any [JsonConstructor]-annotated ctor means STJ owns construction — never override.
            foreach (var candidate in allConstructors)
            {
                if (candidate.GetCustomAttribute<System.Text.Json.Serialization.JsonConstructorAttribute>() is not null)
                {
                    return;
                }
            }

            // GATE 2: any parameterized constructor means a parameterized creation path may exist (STJ
            // leaves CreateObject null while using its internal parameterized delegate). FAIL-SAFE: if
            // a parameterized ctor is present we do NOT install — overriding it would bypass the
            // parameterized construction and drop get-only ctor-bound members. Only a type whose ONLY
            // constructor is the non-public PARAMETERLESS one is the private-parameterless-only DTO we
            // must enable.
            foreach (var candidate in allConstructors)
            {
                if (candidate.GetParameters().Length > 0)
                {
                    return;
                }
            }

            var ctor = type.GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public,
                binder: null,
                Type.EmptyTypes,
                modifiers: null);

            if (ctor is null || ctor.IsPublic)
            {
                // No parameterless ctor at all, or a public one (already handled by STJ). Only a
                // NON-PUBLIC parameterless ctor with NO parameterized sibling is restored here.
                return;
            }

            typeInfo.CreateObject = () => ctor.Invoke(null);
        }
            /// <summary>
        /// Consumer-added source-generated resolvers, consulted first in the order added, then this library's own
        /// <see cref="ChatterMessageBrokerJsonContext"/>. Resolvers can be added after the option set is built,
        /// because registration runs during host composition while the option set is process-wide.
        /// </summary>
        private sealed class SourceGeneratedResolverChain : IJsonTypeInfoResolver
        {
            private readonly object _gate = new object();
            private IJsonTypeInfoResolver[] _resolvers = { ChatterMessageBrokerJsonContext.Default };

            internal bool HasConsumerResolver => Volatile.Read(ref _resolvers).Length > 1;

            internal void Add(IJsonTypeInfoResolver resolver)
            {
                lock (_gate)
                {
                    if (Array.IndexOf(_resolvers, resolver) >= 0)
                    {
                        return;
                    }

                    var resolvers = new IJsonTypeInfoResolver[_resolvers.Length + 1];
                    Array.Copy(_resolvers, 0, resolvers, 0, _resolvers.Length - 1);
                    resolvers[_resolvers.Length - 1] = resolver;
                    resolvers[_resolvers.Length] = ChatterMessageBrokerJsonContext.Default;
                    Volatile.Write(ref _resolvers, resolvers);
                }
            }

            public JsonTypeInfo GetTypeInfo(Type type, JsonSerializerOptions options)
            {
                foreach (var resolver in Volatile.Read(ref _resolvers))
                {
                    var typeInfo = resolver.GetTypeInfo(type, options);
                    if (typeInfo is not null)
                    {
                        return typeInfo;
                    }
                }

                return null;
            }
        }
    }
}
