using Beam.Core.Cloud;
using Beam.Core.History;
using Beam.UI.Resources;
using Beam.UI.ViewModels;

namespace Beam.UI.Tests.ViewModels;

/// <summary>EXP-04: explicit confirmation, accurate link policy, progress, and manual retry only.</summary>
public sealed class UploadConfirmViewModelTests
{
    private static readonly HistoryEntry Entry = new() { Id = "1", FileName = "a.png" };

    [Fact]
    public void Constructing_does_not_upload()
    {
        var calls = 0;
        using var vm = new UploadConfirmViewModel(null, null, _ =>
        {
            calls++;
            return Task.FromResult(Entry);
        });

        Assert.Equal(0, calls);
        Assert.Equal(UploadStage.Confirm, vm.Stage);
        Assert.Equal(Strings.UploadPolicyUnknown, vm.PolicyText);
    }

    [Fact]
    public async Task Successful_upload_completes_and_requests_close()
    {
        var closed = false;
        using var vm = new UploadConfirmViewModel(null, null, _ => Task.FromResult(Entry));
        vm.CloseRequested += (_, _) => closed = true;

        await vm.UploadCommand.ExecuteAsync(null);

        Assert.Equal(UploadStage.Done, vm.Stage);
        Assert.Same(Entry, vm.Result);
        Assert.True(closed);
    }

    [Fact]
    public async Task Failure_shows_a_mapped_error_and_allows_one_manual_retry()
    {
        var attempts = 0;
        using var vm = new UploadConfirmViewModel(null, null, _ =>
        {
            attempts++;
            return attempts == 1
                ? Task.FromException<HistoryEntry>(new CloudException(CloudErrorKind.RateLimited, "429"))
                : Task.FromResult(Entry);
        });

        await vm.UploadCommand.ExecuteAsync(null);

        Assert.Equal(1, attempts);
        Assert.Equal(UploadStage.Failed, vm.Stage);
        Assert.Equal(Strings.UploadErrorRateLimited, vm.ErrorMessage);
        Assert.Equal(Strings.Retry, vm.UploadButtonText);
        Assert.True(vm.UploadCommand.CanExecute(null));

        await vm.UploadCommand.ExecuteAsync(null);

        Assert.Equal(2, attempts);
        Assert.Equal(UploadStage.Done, vm.Stage);
        Assert.Null(vm.ErrorMessage);
    }

    [Fact]
    public async Task Cancel_during_upload_returns_to_confirmation_without_closing()
    {
        var started = new TaskCompletionSource();
        var closed = false;
        using var vm = new UploadConfirmViewModel(null, null, async token =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, token);
            return Entry;
        });
        vm.CloseRequested += (_, _) => closed = true;

        var upload = vm.UploadCommand.ExecuteAsync(null);
        await started.Task;
        Assert.True(vm.IsUploading);
        Assert.False(vm.UploadCommand.CanExecute(null));

        vm.CancelCommand.Execute(null);
        await upload;

        Assert.Equal(UploadStage.Confirm, vm.Stage);
        Assert.False(closed);

        vm.CancelCommand.Execute(null);
        Assert.True(closed);
    }

    [Fact]
    public void Policy_text_states_link_lifetime_and_rate_limiting()
    {
        var presigned = UploadConfirmViewModel.DescribePolicy(new CloudLinkPolicy(CloudLinkKind.Presigned, TimeSpan.FromDays(7), ServerRateLimited: false));
        var gateway = UploadConfirmViewModel.DescribePolicy(new CloudLinkPolicy(CloudLinkKind.GatewayEnforced, TimeSpan.FromDays(30), ServerRateLimited: true));
        var noExpiry = UploadConfirmViewModel.DescribePolicy(new CloudLinkPolicy(CloudLinkKind.PublicLifecycle, null, ServerRateLimited: true));
        var gatewayManaged = UploadConfirmViewModel.DescribePolicy(new CloudLinkPolicy(CloudLinkKind.GatewayEnforced, null, ServerRateLimited: true));

        Assert.Contains("7", presigned, StringComparison.Ordinal);
        Assert.EndsWith(Strings.UploadPolicyClientThrottle, presigned, StringComparison.Ordinal);
        Assert.Contains("30", gateway, StringComparison.Ordinal);
        Assert.DoesNotContain(Strings.UploadPolicyClientThrottle, gateway, StringComparison.Ordinal);
        Assert.Equal(Strings.UploadPolicyNoExpiry, noExpiry);
        Assert.Equal(Strings.UploadPolicyGatewayManaged, gatewayManaged);
    }

    [Theory]
    [InlineData(CloudErrorKind.Unauthorized, nameof(Strings.UploadErrorUnauthorized))]
    [InlineData(CloudErrorKind.Network, nameof(Strings.UploadErrorNetwork))]
    [InlineData(CloudErrorKind.Server, nameof(Strings.UploadErrorServer))]
    [InlineData(CloudErrorKind.NotConfigured, nameof(Strings.CloudNotConfiguredMessage))]
    [InlineData(CloudErrorKind.InvalidResponse, nameof(Strings.UploadErrorUnknown))]
    public void Errors_map_to_user_messages_without_exception_details(CloudErrorKind kind, string resourceKey)
    {
        var message = UploadConfirmViewModel.DescribeError(new CloudException(kind, "secret-token-in-message"));

        Assert.Equal(Strings.ResourceManager.GetString(resourceKey, Strings.Culture), message);
        Assert.DoesNotContain("secret", message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Transport_errors_map_to_network_message()
    {
        Assert.Equal(Strings.UploadErrorNetwork, UploadConfirmViewModel.DescribeError(new HttpRequestException("x")));
        Assert.Equal(Strings.UploadErrorNetwork, UploadConfirmViewModel.DescribeError(new TimeoutException()));
    }
}
