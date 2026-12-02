using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiAnswerActionTests
{
    [Fact] public void SingleFencedBlockHasCopyCode()
    {
        var blocks = AiAnswerActions.ExtractCode("Before\n```python\nprint('hi')\n```\nAfter");
        Assert.Equal(new AiCodeBlock("python", "print('hi')"), Assert.Single(blocks));
        var actions = AiAnswerActions.Create("```python\nprint('hi')\n```", "Test editor");
        Assert.Equal(new[] { "Paste into Test editor", "Copy code", "Save as snippet" }, actions.Select(a => a.Title));
        Assert.Equal("print('hi')", actions[1].Text);
    }
    [Fact] public void MultipleBlocksAreNumberedAndTagged()
    {
        var actions = AiAnswerActions.Create("```js\na\n```\n```python\nb\n```", "Editor");
        Assert.Equal("Copy code block 1 (js)", actions[1].Title);
        Assert.Equal("Copy code block 2 (python)", actions[2].Title);
    }
    [Fact] public void NestedShorterBackticksStayInCode()
    {
        var code = Assert.Single(AiAnswerActions.ExtractCode("````markdown\n```python\nprint(1)\n```\n````"));
        Assert.Equal("```python\nprint(1)\n```", code.Text);
    }
    [Theory]
    [InlineData("No code, only `inline`.")]
    [InlineData("```python\nunclosed")]
    [InlineData("    ```\nindented\n    ```")]
    public void NoCompletedFenceHasNoCodeAction(string answer) => Assert.DoesNotContain(AiAnswerActions.Create(answer, "Editor"), a => a.Kind == AiAnswerActionKind.CopyCode);
    [Fact] public void TildesIndentedFencesAndCrLf()
    {
        var code = Assert.Single(AiAnswerActions.ExtractCode("  ~~~c++ extra\r\n  int x;\r\n ~~~~\r\n"));
        Assert.Equal("c++", code.Language); Assert.Equal("  int x;", code.Text);
    }
    [Fact] public void ClosingFenceCannotContainCode()
    {
        Assert.Equal("```not a close\nvalue", Assert.Single(AiAnswerActions.ExtractCode("```\n```not a close\nvalue\n```")).Text);
    }
    [Fact] public void EmptyOrStreamingAnswersHaveNoActions()
    {
        Assert.Empty(AiAnswerActions.Create("", "Editor"));
        Assert.Empty(AiAnswerActions.Create("answer", "Editor", streaming: true));
    }
    [Fact] public void SnippetNameIsBoundedAndFlat()
    {
        Assert.Equal("AI answer", AiAnswerActions.SnippetName(""));
        Assert.Equal("My question", AiAnswerActions.SnippetName("My\n question"));
        Assert.Equal(80, AiAnswerActions.SnippetName(new string('a', 100)).Length);
    }
}
