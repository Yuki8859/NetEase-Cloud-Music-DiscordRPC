using System;
using System.Collections.Generic;
using System.Threading;
using DiscordRPC;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;

namespace Kxnrl.Vanessa;

internal enum StatusDisplayType { Name = 0, State = 1, Details = 2 }

internal static class RpcStatusDisplay
{
    private static int _type = (int)StatusDisplayType.Name;

    internal static void Install()
    {
        var resolver = new PresenceContractResolver();
        JsonConvert.DefaultSettings = () => new JsonSerializerSettings { ContractResolver = resolver };
    }

    internal static void Set(StatusDisplayType type)
    {
        if (type is < StatusDisplayType.Name or > StatusDisplayType.Details)
            throw new ArgumentOutOfRangeException(nameof(type));

        Volatile.Write(ref _type, (int)type);
    }

    internal static StatusDisplayType Get() => (StatusDisplayType)Volatile.Read(ref _type);

    private sealed class PresenceContractResolver : DefaultContractResolver, IValueProvider
    {
        protected override IList<JsonProperty> CreateProperties(Type type, MemberSerialization memberSerialization)
        {
            var properties = base.CreateProperties(type, memberSerialization);
            if (type == typeof(RichPresence))
            {
                properties.Add(new JsonProperty
                {
                    PropertyName = "status_display_type",
                    PropertyType = typeof(int),
                    Readable = true,
                    Writable = false,
                    DefaultValueHandling = DefaultValueHandling.Include,
                    ValueProvider = this,
                });
            }
            return properties;
        }

        // Json.NET caches the contract. Read the display type each time it writes an activity.
        object IValueProvider.GetValue(object target) => (int)Get();
        void IValueProvider.SetValue(object target, object? value) => throw new NotSupportedException();
    }
}
