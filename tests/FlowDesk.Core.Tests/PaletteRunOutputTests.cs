using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteRunOutputTests
{
    private static RunCommandSource Source(Func<string, Task>? showOutput, PaletteUsageStore? usage = null) =>
        new(usage ?? new PaletteUsageStore("not-written.json"), _ => Task.CompletedTask,
            () => Task.CompletedTask, () => { }, showOutput);

    [Fact]
    public void ConstructingAndQueryingNeverRunsOrPipesACommand()
    {
        int outputs = 0;
        var source = Source(_ => { outputs++; return Task.CompletedTask; });

        Assert.Empty(source.Query("echo hi", PaletteMode.Commands));
        var row = Assert.Single(source.Query("echo hi"));
        Assert.Equal(0, outputs);
        var action = Assert.Single(row.Item.Actions, a => a.Title == "Run and show output");
        Assert.True(action.RequiresEnter);
        Assert.True(action.KeepsPaletteOpen);
        Assert.False(action.NeedsConfirm);
        Assert.Equal(0, outputs);
    }

    [Fact]
    public void TheOutputActionExistsOnlyWhenTheUiSuppliesAnOutputSurface()
    {
        var withOutput = Assert.Single(Source(_ => Task.CompletedTask).Query("echo hi"));
        Assert.Contains(withOutput.Item.Actions, a => a.Title == "Run and show output");

        var withoutOutput = Assert.Single(Source(null).Query("echo hi"));
        Assert.DoesNotContain(withoutOutput.Item.Actions, a => a.Title == "Run and show output");
        Assert.Equal(3, withoutOutput.Item.Actions.Count);
    }

    [Fact]
    public async Task OnlyAnExplicitEnterInvokesTheOutputCallback()
    {
        var usage = new PaletteUsageStore("not-written.json");
        string? captured = null;
        var source = Source(command => { captured = command; return Task.CompletedTask; }, usage);
        var row = Assert.Single(source.Query("echo %OS%"));
        var actions = row.Item.Actions.ToList();
        int index = actions.FindIndex(a => a.Title == "Run and show output");
        var executor = new PaletteActionExecutor(() => TimeSpan.Zero);

        var pointer = await executor.InvokeAsync(row.Item, index, PaletteInvocation.Pointer, _ => { }, _ => { });
        var modified = await executor.InvokeAsync(row.Item, index, PaletteInvocation.ModifiedEnter, _ => { }, _ => { });
        Assert.Equal(PaletteExecution.Invalid, pointer);
        Assert.Equal(PaletteExecution.Invalid, modified);
        Assert.Null(captured);
        Assert.Empty(usage.RunHistory());

        var entered = await executor.InvokeAsync(row.Item, index, PaletteInvocation.Enter, _ => { }, _ => { });
        Assert.Equal(PaletteExecution.Executed, entered);
        Assert.Equal("echo " + Environment.GetEnvironmentVariable("OS"), captured);
        Assert.DoesNotContain("%OS%", captured);
        Assert.Equal("echo %OS%", Assert.Single(usage.RunHistory()));
    }
}
