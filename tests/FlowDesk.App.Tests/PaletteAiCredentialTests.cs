using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public sealed class PaletteAiCredentialTests
{
    [Fact] public void WrapperUsesProviderTargetsAndZerosTransientBuffersWithoutPrintingSecrets()
    {
        var backend = new FakeBackend(); var store = new AiCredentialStore(backend);
        store.Save(AiProviderKind.Anthropic, "fake-test-key-1234");
        Assert.Equal("FlowDesk/ai/Anthropic", backend.Target); Assert.All(backend.WriteBuffer!, b => Assert.Equal(0, b));
        Assert.Equal("fake-test-key-1234", store.Read(AiProviderKind.Anthropic)); Assert.All(backend.ReadBuffer!, b => Assert.Equal(0, b));
        Assert.DoesNotContain("fake-test-key", store.ToString()); store.Remove(AiProviderKind.Anthropic); Assert.Null(store.Read(AiProviderKind.Anthropic));
        Assert.NotEqual(AiCredentialStore.Target(AiProviderKind.Anthropic), AiCredentialStore.Target(AiProviderKind.OpenAICompatible));
    }
    [Fact] public void OldSettingsHaveNoKeyFieldsAndInvalidKeysAreNotEchoedInErrors()
    {
        var settings = AppSettings.FromJson("{}"); Assert.Equal("claude-opus-5-5", settings.Ai.Model);
        string json = settings.ToJson(); Assert.DoesNotContain("ApiKey", json); Assert.DoesNotContain("Credential", json);
        var error = Assert.Throws<AiAnswerException>(() => new AiCredentialStore(new FakeBackend()).Save(AiProviderKind.Anthropic, "fake-test-key\n"));
        Assert.DoesNotContain("fake-test-key", error.ToString());
    }
    [Fact] public void SettingsUsePasswordBoxNeverRedisplaySavedKeyAndTestRequiresEnter()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "AppSources", "Views");
        string markup = File.ReadAllText(Path.Combine(root, "AiSettingsPanel.xaml"));
        Assert.Contains("<PasswordBox x:Name=\"KeyBox\"", markup);
        Assert.Contains("Your question is sent to the provider you choose only when you press Enter.", markup);
        Assert.Contains("Safe actions send the names of your apps, workspaces and settings to the provider so it can plan.", markup);
        string source = File.ReadAllText(Path.Combine(root, "AiSettingsPanel.xaml.cs"));
        Assert.DoesNotContain("KeyBox.Password = key", source); Assert.Contains("KeyBox.Password = \"\"", source);
        Assert.Contains("if (!enter) args.Cancel = true", source);
        string window = File.ReadAllText(Path.Combine(root, "CommandPaletteWindow.Ai.cs"));
        Assert.Contains("if (answer.Streaming) answer.Cancel(); else ReturnFromAnswer()", window);
        Assert.Contains("SearchBox.IsReadOnly = visible", window);
        Assert.Contains("_ = LoadAnswerAsync(", window);
        Assert.Contains("live.WithAttachments(submitted)", window);
        Assert.Contains("question, AiAttachments.Note(submitted)", window);
        Assert.Contains("TimeSpan.FromMilliseconds(40)", window);
        Assert.Contains("AnswerBody.Focus(FocusState.Programmatic)", window);
        Assert.DoesNotContain("WebView", markup);
    }
    [Fact] public void EveryProviderUsesItsOwnCredentialTargetAndNeverMixesKeys()
    {
        var backend = new KeyedBackend(); var store = new AiCredentialStore(backend);
        foreach (var provider in Enum.GetValues<AiProviderKind>())
        {
            Assert.Equal("FlowDesk/ai/" + provider, AiCredentialStore.Target(provider));
            store.Save(provider, "key-" + provider);
        }
        Assert.Equal(5, backend.Values.Count);
        Assert.Contains("FlowDesk/ai/OpenRouter", backend.Values.Keys); Assert.Contains("FlowDesk/ai/DeepSeek", backend.Values.Keys);
        Assert.Contains("FlowDesk/ai/OpenCodeGo", backend.Values.Keys);
        foreach (var provider in Enum.GetValues<AiProviderKind>()) Assert.Equal("key-" + provider, store.Read(provider));
        store.Remove(AiProviderKind.OpenRouter);
        Assert.Null(store.Read(AiProviderKind.OpenRouter)); Assert.Equal("key-DeepSeek", store.Read(AiProviderKind.DeepSeek));
        Assert.Equal("key-Anthropic", store.Read(AiProviderKind.Anthropic));
        Assert.Throws<ArgumentException>(() => AiCredentialStore.Target((AiProviderKind)99));
        Assert.DoesNotContain("key-", store.ToString());
    }

    [Fact] public void SettingsMigrateLegacyModelPerProviderAndWriteNoKeyFields()
    {
        var settings = AppSettings.FromJson("{\"Ai\":{\"Provider\":\"DeepSeek\",\"Model\":\"my-deepseek\"}}");
        Assert.Equal(AiProviderKind.DeepSeek, settings.Ai.Provider);
        Assert.Equal("my-deepseek", settings.Ai.DeepSeekModel); Assert.Equal("my-deepseek", settings.Ai.Model);
        Assert.Equal(new AiOptions().AnthropicModel, settings.Ai.AnthropicModel);
        Assert.Equal(new AiOptions().OpenRouterModel, settings.Ai.OpenRouterModel);
        Assert.Equal(new AiOptions().OpenCodeGoModel, settings.Ai.OpenCodeGoModel);
        string json = settings.ToJson();
        Assert.Contains("\"DeepSeekModel\"", json); Assert.Contains("\"OpenRouterModel\"", json);
        Assert.Contains("\"OpenCodeGoModel\"", json);
        foreach (string name in new[] { "ApiKey", "Key", "Credential", "Secret" }) Assert.DoesNotContain("\"" + name + "\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact] public void ProviderChoicesMapByTagAndFixedEndpointsStayReadOnly()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "AppSources", "Views");
        string markup = File.ReadAllText(Path.Combine(root, "AiSettingsPanel.xaml"));
        foreach (string provider in new[] { "Anthropic", "OpenAICompatible", "OpenRouter", "DeepSeek", "OpenCodeGo" })
            Assert.Contains("Tag=\"" + provider + "\"", markup);
        Assert.Contains("Each provider keeps its own model.", markup);
        string source = File.ReadAllText(Path.Combine(root, "AiSettingsPanel.xaml.cs"));
        Assert.Contains("((item as ComboBoxItem)?.Tag as string) switch", source);
        Assert.Contains("nameof(AiProviderKind.OpenRouter) => AiProviderKind.OpenRouter", source);
        Assert.Contains("nameof(AiProviderKind.DeepSeek) => AiProviderKind.DeepSeek", source);
        Assert.Contains("nameof(AiProviderKind.OpenCodeGo) => AiProviderKind.OpenCodeGo", source);
        Assert.DoesNotContain("(AiProviderKind)ProviderBox.SelectedIndex", source);
        Assert.DoesNotContain("SelectedIndex =", source);
        Assert.Contains("draft = draft with { Model = ModelBox.Text.Trim() }", source);
        Assert.Contains("draft = draft with { Provider = provider }", source);
        Assert.Contains("EndpointBox.IsReadOnly = draft.Provider != AiProviderKind.OpenAICompatible", source);
        Assert.Contains("AiRules.BaseUrl(draft)", source);
        Assert.Contains("KeyBox.Password = \"\"", source);
        Assert.DoesNotContain("KeyBox.Password = key", source);
    }

    [Fact] public void SaveAiSettingsSavesATypedKeyAndTestUsesItWithoutASecondSaveButton()
    {
        string root = Path.Combine(AppContext.BaseDirectory, "AppSources", "Views");
        string markup = File.ReadAllText(Path.Combine(root, "AiSettingsPanel.xaml"));
        Assert.DoesNotContain("x:Name=\"SaveButton\"", markup);
        Assert.Contains("The key is saved when you press Save AI settings.", markup);
        string source = File.ReadAllText(Path.Combine(root, "AiSettingsPanel.xaml.cs"));
        Assert.DoesNotContain("SaveButton", source); Assert.DoesNotContain("Save_Click", source);
        Assert.Contains("AiKeyRules.TypedKey(KeyBox.Password)", source);
        Assert.Contains("credentials.Save(options.Provider, typed)", source);
        Assert.Contains("AiKeyRules.Choose(KeyBox.Password, saved, Options)", source);
        Assert.Contains("ErrorText.Text = choice.Message!", source);
        Assert.Contains("apiKeyOverride: choice.Key", source);
    }

    [Fact] public void NativeBlobLimitAndMalformedCredentialsAreRejectedWithoutEchoingData()
    {
        var backend = new FakeBackend(); var store = new AiCredentialStore(backend);
        store.Save(AiProviderKind.Anthropic, new string('x', 1280)); Assert.NotNull(store.Read(AiProviderKind.Anthropic));
        Assert.Throws<AiAnswerException>(() => store.Save(AiProviderKind.Anthropic, new string('x', 1281)));
        backend.Write("fake", [65]); Assert.Throws<AiAnswerException>(() => store.Read(AiProviderKind.Anthropic));
        backend.Write("fake", new byte[2562]); Assert.Throws<AiAnswerException>(() => store.Read(AiProviderKind.Anthropic));
    }
    private sealed class FakeBackend : IAiCredentialBackend
    {
        private byte[]? stored;
        public byte[]? WriteBuffer, ReadBuffer;
        public string? Target;
        public byte[]? Read(string target) { Target = target; return ReadBuffer = stored?.ToArray(); }
        public void Write(string target, byte[] value) { Target = target; WriteBuffer = value; stored = value.ToArray(); }
        public void Delete(string target) { Target = target; stored = null; }
    }
    private sealed class KeyedBackend : IAiCredentialBackend
    {
        public Dictionary<string, byte[]> Values { get; } = new(StringComparer.Ordinal);
        public byte[]? Read(string target) => Values.TryGetValue(target, out var value) ? value.ToArray() : null;
        public void Write(string target, byte[] value) => Values[target] = value.ToArray();
        public void Delete(string target) => Values.Remove(target);
    }
}
