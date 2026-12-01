using System.Reflection;
using System.Net.Http.Json;
using HelloAgents.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Streams;

namespace HelloAgents.Tests;

public class UserMessageIngressTests
{
    [Test]
    [Arguments(null)]
    [Arguments("execution")]
    public async Task WaitsForAdmissionAfterPublishing(string? executionId)
    {
        var admission = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = new List<string>();
        ChatMessage? published = null;
        var stream = CreateProxy<IAsyncStream<ChatMessage>>((method, args) =>
        {
            if (method.Name != "OnNextAsync") throw new InvalidOperationException(method.Name);
            calls.Add("publish");
            published = (ChatMessage)args![0]!;
            return Task.CompletedTask;
        });
        var group = CreateProxy<IChatGroupGrain>((method, args) =>
        {
            if (method.Name != "RaiseEventAsync") throw new InvalidOperationException(method.Name);
            calls.Add("admit");
            if ((string?)args![0] != "hello") throw new InvalidOperationException("Unexpected input");
            return admission.Task;
        });
        var provider = CreateProxy<IStreamProvider>((method, _) =>
            method.Name == "GetStream" ? stream : throw new InvalidOperationException(method.Name));
        using var services = new ServiceCollection()
            .AddKeyedSingleton("ChatMessages", provider)
            .BuildServiceProvider();
        var client = CreateProxy<IClusterClient>((method, _) => method.Name switch
        {
            "get_ServiceProvider" => services,
            "GetGrain" => group,
            _ => throw new InvalidOperationException(method.Name)
        });

        var pending = new UserMessageIngress(client).SendAsync("group", "User", "hello");
        await Assert.That(pending.IsCompleted).IsFalse();
        await Assert.That(string.Join(",", calls)).IsEqualTo("publish,admit");

        admission.SetResult(executionId);
        var message = await pending;
        await Assert.That(message).IsEqualTo(published);
        await Assert.That(message.GroupId).IsEqualTo("group");
        await Assert.That(message.Content).IsEqualTo("hello");
    }

    [Test]
    public async Task AdmissionFailureIsNotAcknowledged()
    {
        var stream = CreateProxy<IAsyncStream<ChatMessage>>((method, _) =>
            method.Name == "OnNextAsync" ? Task.CompletedTask : throw new InvalidOperationException(method.Name));
        var group = CreateProxy<IChatGroupGrain>((method, _) =>
            method.Name == "RaiseEventAsync"
                ? Task.FromException<string?>(new InvalidOperationException("admission failed"))
                : throw new InvalidOperationException(method.Name));
        var provider = CreateProxy<IStreamProvider>((method, _) =>
            method.Name == "GetStream" ? stream : throw new InvalidOperationException(method.Name));
        using var services = new ServiceCollection()
            .AddKeyedSingleton("ChatMessages", provider)
            .BuildServiceProvider();
        var client = CreateProxy<IClusterClient>((method, _) => method.Name switch
        {
            "get_ServiceProvider" => services,
            "GetGrain" => group,
            _ => throw new InvalidOperationException(method.Name)
        });

        var failed = false;
        try
        {
            await new UserMessageIngress(client).SendAsync("group", "User", "hello");
        }
        catch (InvalidOperationException ex) when (ex.Message == "admission failed")
        {
            failed = true;
        }

        await Assert.That(failed).IsTrue();
    }

    [Test]
    public async Task HttpRejectsFailedAdmissionAndAcceptsRetry()
    {
        var admissions = 0;
        var stream = CreateProxy<IAsyncStream<ChatMessage>>((method, _) =>
            method.Name == "OnNextAsync" ? Task.CompletedTask : throw new InvalidOperationException(method.Name));
        var group = CreateProxy<IChatGroupGrain>((method, _) =>
        {
            if (method.Name != "RaiseEventAsync") throw new InvalidOperationException(method.Name);
            return ++admissions == 1
                ? Task.FromException<string?>(new InvalidOperationException("admission failed"))
                : Task.FromResult<string?>("execution");
        });
        var provider = CreateProxy<IStreamProvider>((method, _) =>
            method.Name == "GetStream" ? stream : throw new InvalidOperationException(method.Name));
        using var services = new ServiceCollection()
            .AddKeyedSingleton("ChatMessages", provider)
            .BuildServiceProvider();
        var client = CreateProxy<IClusterClient>((method, _) => method.Name switch
        {
            "get_ServiceProvider" => services,
            "GetGrain" => group,
            _ => throw new InvalidOperationException(method.Name)
        });

        var builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseTestServer();
        builder.Services.AddSingleton(client);
        builder.Services.AddSingleton<IGrainFactory>(client);
        builder.Services.AddScoped<UserMessageIngress>();
        builder.Services.AddScoped<GroupLifecycleService>();
        builder.Services.AddScoped<OrchestratorService>();
        builder.Services.AddSingleton<DeploymentRegistry>();
        await using var app = builder.Build();
        app.MapAllEndpoints();
        await app.StartAsync();
        using var http = app.GetTestClient();
        var request = new SendMessageRequest("User", "hello");

        var firstFailed = false;
        try
        {
            using var response = await http.PostAsJsonAsync(Routes.GroupMessages("group"), request);
            firstFailed = !response.IsSuccessStatusCode;
        }
        catch (InvalidOperationException ex) when (ex.Message == "admission failed")
        {
            firstFailed = true;
        }
        await Assert.That(firstFailed).IsTrue();
        using var retry = await http.PostAsJsonAsync(Routes.GroupMessages("group"), request);
        await Assert.That(retry.IsSuccessStatusCode).IsTrue();
        await Assert.That(admissions).IsEqualTo(2);
    }

    private static T CreateProxy<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class
    {
        var proxy = DispatchProxy.Create<T, TestProxy>();
        ((TestProxy)(object)proxy).Handler = handler;
        return proxy;
    }
}

public class TestProxy : DispatchProxy
{
    public required Func<MethodInfo, object?[]?, object?> Handler { get; set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        => Handler(targetMethod!, args);
}
