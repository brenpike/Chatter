using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Reflection;
using Xunit;

namespace Chatter.MessageBrokers.Reliability.Cosmos.Tests.UsingCosmosReliabilityExtensions
{
    // The Azure Cosmos DB SDK fails at runtime when trimmed or published as Native AOT, so every registration entry point
    // must warn an AOT or trimmed app at build time.
    public class WhenTargetingNativeAot
    {
        public static TheoryData<string> EntryPoints() => new TheoryData<string>
        {
            "WithCosmosDocumentReliability",
            nameof(CosmosInboxServiceCollectionExtensions.WithCosmosInbox),
            nameof(CosmosOutboxRelayServiceCollectionExtensions.AddCosmosOutboxRelay),
        };

        [Theory]
        [MemberData(nameof(EntryPoints))]
        public void MustWarnTrimmedAndNativeAotAppsAtEveryOverload(string name)
        {
            MethodInfo[] overloads = new[] { typeof(CosmosInboxServiceCollectionExtensions).Assembly.GetType("Microsoft.Extensions.DependencyInjection.Extensions"), typeof(CosmosInboxServiceCollectionExtensions), typeof(CosmosOutboxRelayServiceCollectionExtensions) }
                .SelectMany(type => type.GetMethods(BindingFlags.Public | BindingFlags.Static))
                .Where(method => method.Name == name)
                .ToArray();

            overloads.Should().NotBeEmpty();
            foreach (MethodInfo overload in overloads)
            {
                overload.GetCustomAttribute<RequiresUnreferencedCodeAttribute>().Should().NotBeNull(overload.ToString());
                overload.GetCustomAttribute<RequiresDynamicCodeAttribute>().Should().NotBeNull(overload.ToString());
            }
        }
    }
}
