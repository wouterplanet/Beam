using System.Globalization;
using Beam.Core.Cloud;
using Beam.Core.Platform;
using Beam.Core.Settings;
using Beam.Infrastructure.Cloud;
using Beam.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Extensions.Logging;

namespace Beam.UI.ViewModels;

/// <summary>
/// Cloud sharing configuration (UX-03, EXP-03..EXP-06, SEC-01). Secrets are written only to the Windows credential
/// store; they are never put in settings, logged or shown again. Uploads only ever happen on explicit user action.
/// </summary>
internal sealed partial class SettingsCloudViewModel : SettingsSectionViewModel, IDisposable
{
    private readonly ICredentialStore _credentials;
    private readonly CloudShareService _cloud;
    private readonly ILogger _logger;
    private CancellationTokenSource? _testCts;
    private bool _disposed;

    public SettingsCloudViewModel(SettingsContext context, ICredentialStore credentials, CloudShareService cloud, ILogger logger)
        : base(context, SettingsStrings.SectionCloud)
    {
        _credentials = credentials;
        _cloud = cloud;
        _logger = logger;
        Providers =
        [
            new(CloudProviderKind.None, SettingsStrings.CloudProviderNone),
            new(CloudProviderKind.R2Direct, SettingsStrings.CloudProviderR2),
            new(CloudProviderKind.Gateway, SettingsStrings.CloudProviderGateway),
        ];
        RefreshSecretState();
        Load(context.Settings.Current);
    }

    public IReadOnlyList<SettingsChoice<CloudProviderKind>> Providers { get; }

    public decimal MaxExpiryDays => CloudSettings.MaxPresignedExpiryDays;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsR2), nameof(IsGateway), nameof(IsEnabled))]
    public partial SettingsChoice<CloudProviderKind>? SelectedProvider { get; set; }

    public bool IsR2 => SelectedProvider?.Value == CloudProviderKind.R2Direct;

    public bool IsGateway => SelectedProvider?.Value == CloudProviderKind.Gateway;

    public bool IsEnabled => IsR2 || IsGateway;

    [ObservableProperty]
    public partial string R2AccountId { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAccountIdError))]
    public partial string? AccountIdError { get; set; }

    public bool HasAccountIdError => !string.IsNullOrEmpty(AccountIdError);

    [ObservableProperty]
    public partial string R2Bucket { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBucketError))]
    public partial string? BucketError { get; set; }

    public bool HasBucketError => !string.IsNullOrEmpty(BucketError);

    [ObservableProperty]
    public partial string R2AccessKeyId { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(UsesPresignedLinks))]
    public partial string R2PublicBaseUrl { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPublicBaseUrlError))]
    public partial string? PublicBaseUrlError { get; set; }

    public bool HasPublicBaseUrlError => !string.IsNullOrEmpty(PublicBaseUrlError);

    /// <summary>Presigned links (and their expiry) are used when no public base URL is set.</summary>
    public bool UsesPresignedLinks => string.IsNullOrWhiteSpace(R2PublicBaseUrl);

    [ObservableProperty]
    public partial decimal? ExpiryDays { get; set; }

    [ObservableProperty]
    public partial string GatewayUrl { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasGatewayUrlError))]
    public partial string? GatewayUrlError { get; set; }

    public bool HasGatewayUrlError => !string.IsNullOrEmpty(GatewayUrlError);

    [ObservableProperty]
    public partial decimal? UploadsPerMinute { get; set; }

    /// <summary>Write-only input for a new R2 secret access key; cleared after saving.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveR2SecretCommand))]
    public partial string R2SecretInput { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(R2SecretStateText))]
    [NotifyCanExecuteChangedFor(nameof(RemoveR2SecretCommand))]
    public partial bool HasR2Secret { get; private set; }

    public string R2SecretStateText => HasR2Secret ? SettingsStrings.SecretStored : SettingsStrings.SecretNotStored;

    /// <summary>Write-only input for a new gateway API key; cleared after saving.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveGatewayKeyCommand))]
    public partial string GatewayKeyInput { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(GatewayKeyStateText))]
    [NotifyCanExecuteChangedFor(nameof(RemoveGatewayKeyCommand))]
    public partial bool HasGatewayKey { get; private set; }

    public string GatewayKeyStateText => HasGatewayKey ? SettingsStrings.SecretStored : SettingsStrings.SecretNotStored;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSecretError))]
    public partial string? SecretError { get; set; }

    public bool HasSecretError => !string.IsNullOrEmpty(SecretError);

    /// <summary>Link policy of the configured provider, or what is still missing.</summary>
    [ObservableProperty]
    public partial string StatusText { get; private set; } = string.Empty;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestConnectionCommand))]
    public partial bool IsConfigured { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestConnectionCommand))]
    public partial bool IsTesting { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTestResult))]
    public partial string? TestResult { get; private set; }

    [ObservableProperty]
    public partial bool TestSucceeded { get; private set; }

    public bool HasTestResult => !string.IsNullOrEmpty(TestResult);

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _testCts?.Cancel();
        _testCts?.Dispose();
        _testCts = null;
    }

    public override void ShowErrors(IReadOnlyList<SettingsError> errors)
    {
        var cloud = Current.Cloud;
        PublicBaseUrlError = errors.Any(e => SettingsErrorText.IsUrlError(e, cloud.R2PublicBaseUrl)) ? SettingsStrings.ErrorUrlNotHttps : null;
        GatewayUrlError = errors.Any(e => SettingsErrorText.IsUrlError(e, cloud.GatewayUrl)) ? SettingsStrings.ErrorUrlNotHttps : null;
    }

    protected override void OnLoad(BeamSettings settings)
    {
        var cloud = settings.Cloud;
        SelectedProvider = Providers.FirstOrDefault(p => p.Value == cloud.Provider) ?? Providers[0];
        R2AccountId = cloud.R2AccountId;
        R2Bucket = cloud.R2Bucket;
        R2AccessKeyId = cloud.R2AccessKeyId;
        R2PublicBaseUrl = cloud.R2PublicBaseUrl;
        ExpiryDays = cloud.R2PresignedExpiryDays;
        GatewayUrl = cloud.GatewayUrl;
        UploadsPerMinute = cloud.ClientUploadsPerMinute;
        PublicBaseUrlError = null;
        GatewayUrlError = null;
        ValidateR2Fields();
        RefreshStatus();
    }

    partial void OnSelectedProviderChanged(SettingsChoice<CloudProviderKind>? value)
    {
        if (value is not null)
        {
            TestResult = null;
            ApplyCloud(c => c with { Provider = value.Value });
        }
    }

    partial void OnR2AccountIdChanged(string value)
    {
        ValidateR2Fields();
        ApplyCloud(c => c with { R2AccountId = value ?? string.Empty });
    }

    partial void OnR2BucketChanged(string value)
    {
        ValidateR2Fields();
        ApplyCloud(c => c with { R2Bucket = value ?? string.Empty });
    }

    partial void OnR2AccessKeyIdChanged(string value) => ApplyCloud(c => c with { R2AccessKeyId = value ?? string.Empty });

    partial void OnR2PublicBaseUrlChanged(string value)
    {
        if (IsLoading)
        {
            return;
        }

        var url = value ?? string.Empty;
        PublicBaseUrlError = Apply(s => s with { Cloud = s.Cloud with { R2PublicBaseUrl = url } }, e => SettingsErrorText.IsUrlError(e, url));
        AfterCloudChange();
    }

    partial void OnExpiryDaysChanged(decimal? value)
    {
        if (value is { } days)
        {
            ApplyCloud(c => c with { R2PresignedExpiryDays = (int)Math.Clamp(Math.Round(days), 1, CloudSettings.MaxPresignedExpiryDays) });
        }
    }

    partial void OnGatewayUrlChanged(string value)
    {
        if (IsLoading)
        {
            return;
        }

        var url = value ?? string.Empty;
        GatewayUrlError = Apply(s => s with { Cloud = s.Cloud with { GatewayUrl = url } }, e => SettingsErrorText.IsUrlError(e, url));
        AfterCloudChange();
    }

    partial void OnUploadsPerMinuteChanged(decimal? value)
    {
        if (value is { } perMinute)
        {
            ApplyCloud(c => c with { ClientUploadsPerMinute = (int)Math.Clamp(Math.Round(perMinute), 1, 60) });
        }
    }

    [RelayCommand(CanExecute = nameof(CanSaveR2Secret))]
    private void SaveR2Secret()
    {
        if (StoreSecret(CredentialNames.R2SecretAccessKey, R2SecretInput))
        {
            R2SecretInput = string.Empty;
        }
    }

    private bool CanSaveR2Secret() => !string.IsNullOrWhiteSpace(R2SecretInput);

    [RelayCommand(CanExecute = nameof(HasR2Secret))]
    private void RemoveR2Secret() => DeleteSecret(CredentialNames.R2SecretAccessKey);

    [RelayCommand(CanExecute = nameof(CanSaveGatewayKey))]
    private void SaveGatewayKey()
    {
        if (StoreSecret(CredentialNames.GatewayApiKey, GatewayKeyInput))
        {
            GatewayKeyInput = string.Empty;
        }
    }

    private bool CanSaveGatewayKey() => !string.IsNullOrWhiteSpace(GatewayKeyInput);

    [RelayCommand(CanExecute = nameof(HasGatewayKey))]
    private void RemoveGatewayKey() => DeleteSecret(CredentialNames.GatewayApiKey);

    [RelayCommand(CanExecute = nameof(CanTestConnection))]
    private async Task TestConnectionAsync()
    {
        _testCts?.Dispose();
        _testCts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        var token = _testCts.Token;
        IsTesting = true;
        TestResult = null;
        TestSucceeded = false;
        try
        {
            await Task.Run(() => _cloud.TestConnectionAsync(token), token);
            TestSucceeded = true;
            TestResult = SettingsStrings.CloudTestSucceeded;
        }
        catch (OperationCanceledException) when (_disposed)
        {
            return;
        }
        catch (OperationCanceledException)
        {
            TestResult = Strings.UploadErrorNetwork;
        }
        catch (CloudException ex) when (ex.Kind == CloudErrorKind.NotConfigured)
        {
            TestResult = StatusText;
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Cloud connection test failed: {ErrorType}", ex.GetType().Name);
            TestResult = UploadConfirmViewModel.DescribeError(ex);
        }
        finally
        {
            if (!_disposed)
            {
                IsTesting = false;
            }
        }
    }

    private bool CanTestConnection() => IsConfigured && !IsTesting;

    private void ApplyCloud(Func<CloudSettings, CloudSettings> change)
    {
        if (IsLoading)
        {
            return;
        }

        Apply(s => s with { Cloud = change(s.Cloud) });
        AfterCloudChange();
    }

    private void AfterCloudChange()
    {
        if (!IsLoading)
        {
            TestResult = null;
            RefreshStatus();
        }
    }

    private void ValidateR2Fields()
    {
        var account = R2AccountId.Trim();
        var bucket = R2Bucket.Trim();
        AccountIdError = account.Length > 0 && !R2CloudProvider.IsValidAccountId(account) ? SettingsStrings.CloudAccountIdInvalid : null;
        BucketError = bucket.Length > 0 && !R2CloudProvider.IsValidBucket(bucket) ? SettingsStrings.CloudBucketInvalid : null;
    }

    private bool StoreSecret(string name, string secret)
    {
        try
        {
            _credentials.Write(name, secret.Trim());
            SecretError = null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or UnauthorizedAccessException)
        {
            // Never log the secret or the exception message, which might echo input.
            _logger.LogWarning("Storing a cloud credential failed: {ErrorType}", ex.GetType().Name);
            SecretError = SettingsStrings.SecretSaveFailed;
            return false;
        }

        RefreshSecretState();
        TestResult = null;
        RefreshStatus();
        return true;
    }

    private void DeleteSecret(string name)
    {
        try
        {
            _credentials.Delete(name);
            SecretError = null;
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Removing a cloud credential failed: {ErrorType}", ex.GetType().Name);
            SecretError = SettingsStrings.SecretRemoveFailed;
        }

        RefreshSecretState();
        TestResult = null;
        RefreshStatus();
    }

    private void RefreshSecretState()
    {
        HasR2Secret = HasCredential(CredentialNames.R2SecretAccessKey);
        HasGatewayKey = HasCredential(CredentialNames.GatewayApiKey);
    }

    private bool HasCredential(string name)
    {
        try
        {
            return !string.IsNullOrEmpty(_credentials.Read(name));
        }
        catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Reading a cloud credential failed: {ErrorType}", ex.GetType().Name);
            return false;
        }
    }

    private void RefreshStatus()
    {
        var cloud = Current.Cloud;
        CloudLinkPolicy? policy = null;
        if (cloud.Provider != CloudProviderKind.None)
        {
            try
            {
                policy = _cloud.CurrentPolicy;
            }
            catch (Exception ex) when (ex is InvalidOperationException or UnauthorizedAccessException)
            {
                _logger.LogWarning("Reading the cloud configuration failed: {ErrorType}", ex.GetType().Name);
            }
        }

        IsConfigured = policy is not null;
        StatusText = cloud.Provider switch
        {
            CloudProviderKind.None => SettingsStrings.CloudStatusOff,
            _ when policy?.Kind == CloudLinkKind.GatewayEnforced => SettingsStrings.CloudStatusGateway,
            _ when policy is not null => UploadConfirmViewModel.DescribePolicy(policy),
            _ => string.Format(CultureInfo.CurrentCulture, SettingsStrings.CloudStatusIncomplete, string.Join(", ", MissingItems(cloud))),
        };
    }

    private IEnumerable<string> MissingItems(CloudSettings cloud)
    {
        if (cloud.Provider == CloudProviderKind.R2Direct)
        {
            if (!R2CloudProvider.IsValidAccountId(cloud.R2AccountId))
            {
                yield return SettingsStrings.CloudR2AccountId;
            }

            if (!R2CloudProvider.IsValidBucket(cloud.R2Bucket))
            {
                yield return SettingsStrings.CloudR2Bucket;
            }

            if (string.IsNullOrWhiteSpace(cloud.R2AccessKeyId))
            {
                yield return SettingsStrings.CloudR2AccessKeyId;
            }

            if (!HasR2Secret)
            {
                yield return SettingsStrings.CloudR2SecretAccessKey;
            }
        }
        else
        {
            if (!SettingsValidator.IsHttpsUrl(cloud.GatewayUrl))
            {
                yield return SettingsStrings.CloudGatewayUrl;
            }

            if (!HasGatewayKey)
            {
                yield return SettingsStrings.CloudGatewayApiKey;
            }
        }
    }
}
