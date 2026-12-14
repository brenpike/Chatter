using Microsoft.Extensions.Configuration;
using System.Diagnostics.CodeAnalysis;

namespace Chatter.MessageBrokers.Configuration
{
    internal static class ConfigurationBinding
    {
        // The configuration binding source generator refuses BindNonPublicProperties, which the internal-set
        // options types need, so the reflection binder stays. It makes generic types only for collections and
        // dictionaries, which no bound options type declares; DynamicallyAccessedMembers keeps every member it reads.
        [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "TOptions keeps all members.")]
        [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "Bound options types declare no collections.")]
        internal static void Bind<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.All)] TOptions>(
            IConfiguration section, TOptions options, bool bindNonPublicProperties = false)
            => section.Bind(options, o => o.BindNonPublicProperties = bindNonPublicProperties);
    }
}
