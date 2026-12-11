using System.Globalization;
using Avalonia.Media.Imaging;
using Beam.Core.Cloud;
using Beam.Core.History;
using Beam.UI.Resources;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Beam.UI.ViewModels;

public enum UploadStage
{
    Confirm,
    Uploading,
    Failed,
    Done,
}

/// <summary>
/// EXP-04 upload flow: show the exact image and link policy, upload only after explicit confirmation,
/// show progress, and offer manual retry on failure (no automatic retries).
/// </summary>
public sealed partial class UploadConfirmViewModel : ObservableObject, IDisposable
{
    private readonly Func<CancellationToken, Task<HistoryEntry>> _upload;
    private CancellationTokenSource? _cts;

    public UploadConfirmViewModel(Bitmap? preview, CloudLinkPolicy? policy, Func<CancellationToken, Task<HistoryEntry>> upload)
    {
        ArgumentNullException.ThrowIfNull(upload);
        Preview = preview;
        _upload = upload;
        PolicyText = DescribePolicy(policy);
        Stage = UploadStage.Confirm;
    }

    public event EventHandler? CloseRequested;

    public Bitmap? Preview { get; }

    public string PolicyText { get; }

    public string PrivacyText { get; } = Strings.UploadPrivacyNote;

    public HistoryEntry? Result { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsUploading), nameof(HasError), nameof(UploadButtonText))]
    [NotifyCanExecuteChangedFor(nameof(UploadCommand))]
    public partial UploadStage Stage { get; private set; }

    [ObservableProperty]
    public partial string? ErrorMessage { get; private set; }

    public bool IsUploading => Stage == UploadStage.Uploading;

    public bool HasError => Stage == UploadStage.Failed;

    public string UploadButtonText => Stage == UploadStage.Failed ? Strings.Retry : Strings.Upload;

    public static string DescribePolicy(CloudLinkPolicy? policy)
    {
        if (policy is null)
        {
            return Strings.UploadPolicyUnknown;
        }

        var days = policy.LinkLifetime is { } lifetime ? Math.Max(1, (int)Math.Round(lifetime.TotalDays)) : 0;
        var text = policy.Kind switch
        {
            CloudLinkKind.Presigned => string.Format(CultureInfo.CurrentCulture, Strings.UploadPolicyPresigned, days),
            CloudLinkKind.GatewayEnforced when days > 0 => string.Format(CultureInfo.CurrentCulture, Strings.UploadPolicyGateway, days),
            CloudLinkKind.GatewayEnforced => Strings.UploadPolicyGatewayManaged,
            CloudLinkKind.PublicLifecycle when days > 0 => string.Format(CultureInfo.CurrentCulture, Strings.UploadPolicyLifecycle, days),
            _ => Strings.UploadPolicyNoExpiry,
        };

        return policy.ServerRateLimited ? text : text + " " + Strings.UploadPolicyClientThrottle;
    }

    public static string DescribeError(Exception error) => error switch
    {
        CloudException { Kind: CloudErrorKind.Unauthorized } => Strings.UploadErrorUnauthorized,
        CloudException { Kind: CloudErrorKind.RateLimited } => Strings.UploadErrorRateLimited,
        CloudException { Kind: CloudErrorKind.Network } => Strings.UploadErrorNetwork,
        CloudException { Kind: CloudErrorKind.Server } => Strings.UploadErrorServer,
        CloudException { Kind: CloudErrorKind.NotConfigured } => Strings.CloudNotConfiguredMessage,
        HttpRequestException or TimeoutException => Strings.UploadErrorNetwork,
        _ => Strings.UploadErrorUnknown,
    };

    [RelayCommand(CanExecute = nameof(CanUpload))]
    private async Task UploadAsync()
    {
        Stage = UploadStage.Uploading;
        ErrorMessage = null;
        var cts = _cts = new CancellationTokenSource();
        try
        {
            Result = await _upload(cts.Token);
            Stage = UploadStage.Done;
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            Stage = UploadStage.Confirm;
        }
        catch (Exception ex)
        {
            ErrorMessage = DescribeError(ex);
            Stage = UploadStage.Failed;
        }
        finally
        {
            if (ReferenceEquals(_cts, cts))
            {
                _cts = null;
            }

            cts.Dispose();
        }
    }

    /// <summary>Cancels an in-flight upload (window closed).</summary>
    public void Dispose() => _cts?.Cancel();

    [RelayCommand]
    private void Cancel()
    {
        if (_cts is { } cts)
        {
            cts.Cancel();
            return;
        }

        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private bool CanUpload() => Stage is UploadStage.Confirm or UploadStage.Failed;
}
