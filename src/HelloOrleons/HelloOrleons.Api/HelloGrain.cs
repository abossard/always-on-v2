using Orleans.Runtime;

namespace HelloOrleons.Api;

[GenerateSerializer]
public sealed class HelloGrainState
{
    [Id(0)]
    public long Count { get; set; }
}

public sealed class HelloGrain(
    [PersistentState("hello")] IPersistentState<HelloGrainState> state) : Grain, IHelloGrain
{
    public async Task<HelloResponse> SayHello()
    {
        state.State.Count++;
        await state.WriteStateAsync();
        return new HelloResponse(this.GetPrimaryKeyString(), state.State.Count);
    }
}
