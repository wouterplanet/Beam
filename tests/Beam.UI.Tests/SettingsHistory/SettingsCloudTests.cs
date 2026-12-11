using System.Globalization;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Beam.Core.Cloud;
using Beam.Core.Settings;
using Beam.UI.Resources;
using Beam.UI.ViewModels;

namespace Beam.UI.Tests.SettingsHistory;

/// <summary>CLD-* / SEC-01: cloud configuration, secrets kept only in the credential store and connection tests.</summary>
public sealed class SettingsCloudTests
{
    private const string Secret = "s3cr3t-Value-0123456789";

    [AvaloniaFact]
    public async Task Secrets_are_written_only_to_the_credential_store_and_never_echoed()
    {
        await using var host = new SettingsTestHost();
        var logger = new SettingsRecordingLogger<SettingsViewModel>();
        using var vm = host.CreateViewModel(logger);
        vm.Cloud.SelectedProvider = Provider(vm, CloudProviderKind.R2Direct);
        Assert.False(vm.Cloud.HasR2Secret);
        Assert.Equal(SettingsStrings.SecretNotStored, vm.Cloud.R2SecretStateText);

        vm.Cloud.R2SecretInput = "  " + Secret + " ";
        Assert.True(vm.Cloud.SaveR2SecretCommand.CanExecute(null));
        vm.Cloud.SaveR2SecretCommand.Execute(null);

        Assert.Equal(Secret, host.Credentials.Secrets[CredentialNames.R2SecretAccessKey]);
        Assert.Equal(string.Empty, vm.Cloud.R2SecretInput);
        Assert.True(vm.Cloud.HasR2Secret);
        Assert.Equal(SettingsStrings.SecretStored, vm.Cloud.R2SecretStateText);

        vm.Cloud.GatewayKeyInput = Secret + "-gw";
        vm.Cloud.SaveGatewayKeyCommand.Execute(null);
        Assert.Equal(Secret + "-gw", host.Credentials.Secrets[CredentialNames.GatewayApiKey]);
        Assert.Equal(string.Empty, vm.Cloud.GatewayKeyInput);

        await host.Settings.FlushAsync();
        Assert.DoesNotContain(Secret, JsonSerializer.Serialize(host.Settings.Current), StringComparison.Ordinal);
        Assert.All(host.Store.Saved, s => Assert.DoesNotContain(Secret, JsonSerializer.Serialize(s), StringComparison.Ordinal));
        Assert.All(logger.Lines, line => Assert.DoesNotContain(Secret, line, StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Stored_secrets_can_be_removed()
    {
        await using var host = new SettingsTestHost();
        host.Credentials.Secrets[CredentialNames.R2SecretAccessKey] = Secret;
        using var vm = host.CreateViewModel();
        Assert.True(vm.Cloud.HasR2Secret);
        Assert.True(vm.Cloud.RemoveR2SecretCommand.CanExecute(null));
        Assert.False(vm.Cloud.RemoveGatewayKeyCommand.CanExecute(null));

        vm.Cloud.RemoveR2SecretCommand.Execute(null);

        Assert.False(host.Credentials.Secrets.ContainsKey(CredentialNames.R2SecretAccessKey));
        Assert.False(vm.Cloud.HasR2Secret);
        Assert.False(vm.Cloud.RemoveR2SecretCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task A_failed_secret_write_keeps_the_input_and_logs_nothing_sensitive()
    {
        await using var host = new SettingsTestHost();
        host.Credentials.FailWrites = true;
        var logger = new SettingsRecordingLogger<SettingsViewModel>();
        using var vm = host.CreateViewModel(logger);

        vm.Cloud.GatewayKeyInput = Secret;
        vm.Cloud.SaveGatewayKeyCommand.Execute(null);

        Assert.Equal(SettingsStrings.SecretSaveFailed, vm.Cloud.SecretError);
        Assert.True(vm.Cloud.HasSecretError);
        Assert.Equal(Secret, vm.Cloud.GatewayKeyInput);
        Assert.False(vm.Cloud.HasGatewayKey);
        Assert.NotEmpty(logger.Lines);
        Assert.All(logger.Lines, line => Assert.DoesNotContain(Secret, line, StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public async Task Gateway_url_must_use_https_and_is_normalized()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        vm.Cloud.SelectedProvider = Provider(vm, CloudProviderKind.Gateway);

        vm.Cloud.GatewayUrl = "http://gateway.example.com";

        Assert.Equal(SettingsStrings.ErrorUrlNotHttps, vm.Cloud.GatewayUrlError);
        Assert.Equal(string.Empty, host.Settings.Current.Cloud.GatewayUrl);

        vm.Cloud.GatewayUrl = " https://gateway.example.com/ ";

        Assert.Null(vm.Cloud.GatewayUrlError);
        Assert.Equal("https://gateway.example.com", host.Settings.Current.Cloud.GatewayUrl);
    }

    [AvaloniaFact]
    public async Task R2_public_base_url_is_optional_but_must_use_https()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        vm.Cloud.SelectedProvider = Provider(vm, CloudProviderKind.R2Direct);
        Assert.True(vm.Cloud.UsesPresignedLinks);

        vm.Cloud.R2PublicBaseUrl = "ftp://files.example.com";
        Assert.Equal(SettingsStrings.ErrorUrlNotHttps, vm.Cloud.PublicBaseUrlError);

        vm.Cloud.R2PublicBaseUrl = "https://files.example.com";
        Assert.Null(vm.Cloud.PublicBaseUrlError);
        Assert.False(vm.Cloud.UsesPresignedLinks);
        Assert.Equal("https://files.example.com", host.Settings.Current.Cloud.R2PublicBaseUrl);

        vm.Cloud.ExpiryDays = 30;
        Assert.Equal(CloudSettings.MaxPresignedExpiryDays, host.Settings.Current.Cloud.R2PresignedExpiryDays);
    }

    [AvaloniaFact]
    public async Task R2_fields_are_validated_and_saved()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        vm.Cloud.SelectedProvider = Provider(vm, CloudProviderKind.R2Direct);

        vm.Cloud.R2AccountId = "not valid!";
        Assert.Equal(SettingsStrings.CloudAccountIdInvalid, vm.Cloud.AccountIdError);

        vm.Cloud.R2AccountId = "0123456789abcdef0123456789abcdef";
        vm.Cloud.R2Bucket = "beam-shots";
        vm.Cloud.R2AccessKeyId = "AKID";

        Assert.Null(vm.Cloud.AccountIdError);
        Assert.Null(vm.Cloud.BucketError);
        var cloud = host.Settings.Current.Cloud;
        Assert.Equal(CloudProviderKind.R2Direct, cloud.Provider);
        Assert.Equal("0123456789abcdef0123456789abcdef", cloud.R2AccountId);
        Assert.Equal("beam-shots", cloud.R2Bucket);
        Assert.Equal("AKID", cloud.R2AccessKeyId);
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, SettingsStrings.CloudStatusIncomplete, SettingsStrings.CloudR2SecretAccessKey),
            vm.Cloud.StatusText);
    }

    [AvaloniaFact]
    public async Task Status_lists_missing_items_until_the_provider_is_configured()
    {
        await using var host = new SettingsTestHost();
        using var vm = host.CreateViewModel();
        Assert.Equal(SettingsStrings.CloudStatusOff, vm.Cloud.StatusText);
        Assert.False(vm.Cloud.IsEnabled);

        vm.Cloud.SelectedProvider = Provider(vm, CloudProviderKind.Gateway);

        Assert.True(vm.Cloud.IsGateway);
        Assert.False(vm.Cloud.IsConfigured);
        Assert.False(vm.Cloud.TestConnectionCommand.CanExecute(null));
        Assert.Equal(
            string.Format(CultureInfo.CurrentCulture, SettingsStrings.CloudStatusIncomplete, SettingsStrings.CloudGatewayUrl + ", " + SettingsStrings.CloudGatewayApiKey),
            vm.Cloud.StatusText);

        var provider = new SettingsFakeCloudProvider();
        host.CloudFactory.Provider = provider;
        vm.Cloud.GatewayUrl = "https://gateway.example.com";

        Assert.True(vm.Cloud.IsConfigured);
        Assert.True(vm.Cloud.TestConnectionCommand.CanExecute(null));
        Assert.Equal(SettingsStrings.CloudStatusGateway, vm.Cloud.StatusText);

        provider.LinkPolicy = new CloudLinkPolicy(CloudLinkKind.Presigned, TimeSpan.FromDays(3), ServerRateLimited: false);
        vm.Cloud.GatewayUrl = "https://gateway2.example.com";

        Assert.Equal(UploadConfirmViewModel.DescribePolicy(provider.LinkPolicy), vm.Cloud.StatusText);
        Assert.Contains("3", vm.Cloud.StatusText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public async Task Test_connection_shows_busy_state_then_success()
    {
        await using var host = new SettingsTestHost(new BeamSettings { Cloud = new CloudSettings { Provider = CloudProviderKind.Gateway, GatewayUrl = "https://gateway.example.com" } });
        var provider = new SettingsFakeCloudProvider { TestGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        host.CloudFactory.Provider = provider;
        using var vm = host.CreateViewModel();
        Assert.True(vm.Cloud.IsConfigured);

        var test = vm.Cloud.TestConnectionCommand.ExecuteAsync(null);

        Assert.True(vm.Cloud.IsTesting);
        Assert.False(vm.Cloud.TestConnectionCommand.CanExecute(null));
        Assert.Null(vm.Cloud.TestResult);

        provider.TestGate.SetResult();
        await test;

        Assert.False(vm.Cloud.IsTesting);
        Assert.True(vm.Cloud.TestSucceeded);
        Assert.Equal(SettingsStrings.CloudTestSucceeded, vm.Cloud.TestResult);
        Assert.Equal(1, provider.TestCalls);
    }

    [AvaloniaFact]
    public async Task Test_connection_failures_are_explained()
    {
        await using var host = new SettingsTestHost(new BeamSettings { Cloud = new CloudSettings { Provider = CloudProviderKind.Gateway, GatewayUrl = "https://gateway.example.com" } });
        host.CloudFactory.Provider = new SettingsFakeCloudProvider { TestError = new CloudException(CloudErrorKind.Unauthorized, "401") };
        using var vm = host.CreateViewModel();

        await vm.Cloud.TestConnectionCommand.ExecuteAsync(null);

        Assert.False(vm.Cloud.TestSucceeded);
        Assert.Equal(Strings.UploadErrorUnauthorized, vm.Cloud.TestResult);
        Assert.True(vm.Cloud.TestConnectionCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public async Task Changing_the_configuration_clears_an_old_test_result()
    {
        await using var host = new SettingsTestHost(new BeamSettings { Cloud = new CloudSettings { Provider = CloudProviderKind.Gateway, GatewayUrl = "https://gateway.example.com" } });
        host.CloudFactory.Provider = new SettingsFakeCloudProvider();
        using var vm = host.CreateViewModel();
        await vm.Cloud.TestConnectionCommand.ExecuteAsync(null);
        Assert.True(vm.Cloud.HasTestResult);

        vm.Cloud.UploadsPerMinute = 5;

        Assert.False(vm.Cloud.HasTestResult);
        Assert.Equal(5, host.Settings.Current.Cloud.ClientUploadsPerMinute);
    }

    private static SettingsChoice<CloudProviderKind> Provider(SettingsViewModel vm, CloudProviderKind kind) => vm.Cloud.Providers.Single(p => p.Value == kind);
}
