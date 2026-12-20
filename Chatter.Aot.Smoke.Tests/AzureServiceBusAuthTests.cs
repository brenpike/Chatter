using Azure.Core;
using Azure.Identity;
using Azure.Messaging.ServiceBus;
using Chatter.Aot.Smoke.Tests.Fakes;
using Chatter.MessageBrokers.AzureServiceBus.Auth;
using Microsoft.Extensions.DependencyInjection;
using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Chatter.Aot.Smoke.Tests;

public class AzureServiceBusAuthTests
{
    private const string AadConnectionString = "Endpoint=sb://aot-smoke-unused.servicebus.windows.net/";

    public static TheoryData<string> CredentialKinds => new() { "secret", "interactive", "managed-identity", "default" };

    [Theory]
    [MemberData(nameof(CredentialKinds))]
    public async Task UseAadTokenProvider_UnderNativeAot_ConstructsTheServiceBusClientWithTheCredential(string kind)
    {
        var chatterBuilder = AotHostFactory.NewAotHost(out var services);
        chatterBuilder.AddAzureServiceBus(asb =>
        {
            asb.WithConnectionString(AadConnectionString);
            _ = kind switch
            {
                "secret" => asb.UseAadTokenProviderWithSecret("client", "secret", "https://login.microsoftonline.com/tenant/"),
                "interactive" => asb.UseAadTokenProviderInteractively("client", "http://localhost"),
                "managed-identity" => asb.UseAadTokenProviderWithManagedIdentity("client"),
                _ => asb.UseAadTokenProviderWithSecret("client", null, null),
            };
        });

        await using var provider = services.BuildServiceProvider();

        Assert.Equal("aot-smoke-unused.servicebus.windows.net", provider.GetRequiredService<ServiceBusClient>().FullyQualifiedNamespace);
    }

    // Drives a real managed identity token request through Azure.Identity and MSAL against a local fake of the
    // App Service identity endpoint, so token acquisition and response parsing run in the native binary.
    [Fact]
    public async Task WithManagedIdentity_UnderNativeAot_AcquiresATokenFromTheIdentityEndpoint()
    {
        var port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var serve = ServeOneTokenAsync(listener);

        Environment.SetEnvironmentVariable("IDENTITY_ENDPOINT", $"http://127.0.0.1:{port}/msi/token");
        Environment.SetEnvironmentVariable("IDENTITY_HEADER", "aot-smoke");
        try
        {
            TokenCredential credential = AadTokenProviderFactory.Create(null).WithManagedIdentity();
            var token = await credential.GetTokenAsync(new TokenRequestContext(["https://servicebus.azure.net/.default"]), CancellationToken.None);

            Assert.Equal("aot-smoke-token", token.Token);
            await serve;
        }
        finally
        {
            Environment.SetEnvironmentVariable("IDENTITY_ENDPOINT", null);
            Environment.SetEnvironmentVariable("IDENTITY_HEADER", null);
        }
    }

    private static async Task ServeOneTokenAsync(HttpListener listener)
    {
        var context = await listener.GetContextAsync();
        var expiresOn = DateTimeOffset.UtcNow.AddHours(1).ToUnixTimeSeconds();
        var body = Encoding.UTF8.GetBytes($$"""{"access_token":"aot-smoke-token","expires_on":"{{expiresOn}}","resource":"https://servicebus.azure.net","token_type":"Bearer"}""");
        context.Response.ContentType = "application/json";
        context.Response.StatusCode = (int)HttpStatusCode.OK;
        await context.Response.OutputStream.WriteAsync(body);
        context.Response.Close();
    }

    private static int FreePort()
    {
        using var socket = new TcpListener(IPAddress.Loopback, 0);
        socket.Start();
        return ((IPEndPoint)socket.LocalEndpoint).Port;
    }
}
