// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using CommunityToolkit.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.AppLifecycle;
using Snap.Hutao.Remastered.Core;
using Snap.Hutao.Remastered.Core.Caching;
using Snap.Hutao.Remastered.Core.IO;
using Snap.Hutao.Remastered.Core.Logging;
using Snap.Hutao.Remastered.Core.Setting;
using Snap.Hutao.Remastered.Factory.ContentDialog;
using Snap.Hutao.Remastered.Factory.Picker;
using Snap.Hutao.Remastered.Factory.Progress;
using Snap.Hutao.Remastered.Service.Metadata.Provider.Proto;
using Snap.Hutao.Remastered.Service.Notification;
using Snap.Hutao.Remastered.ViewModel.Guide;
using Snap.Hutao.Remastered.Win32;
using Snap.Hutao.Remastered.Win32.Foundation;
using System.Collections.ObjectModel;
using System.IO;
using System.Runtime.InteropServices;
using Windows.System;

namespace Snap.Hutao.Remastered.ViewModel.Setting;

[BindableCustomPropertyProvider]
[Service(ServiceLifetime.Scoped)]
public sealed partial class SettingStorageViewModel : Abstraction.ViewModel
{
    private readonly IFileSystemPickerInteraction fileSystemPickerInteraction;
    private readonly IContentDialogFactory contentDialogFactory;
    private readonly IProgressFactory progressFactory;
    private readonly IServiceProvider serviceProvider;
    private readonly BundledImageResources bundledImages;
    private readonly ITaskContext taskContext;
    private readonly IMessenger messenger;
    private readonly IImageCache imageCache;
    private CancellationTokenSource? downloadCts;

    [GeneratedConstructor]
    public partial SettingStorageViewModel(IServiceProvider serviceProvider);

    public partial StaticResourceOptions StaticResourceOptions { get; }

    [ObservableProperty]
    public partial SettingFolderViewModel? CacheFolderView { get; set; }

    [ObservableProperty]
    public partial SettingFolderViewModel? DataFolderView { get; set; }

    [ObservableProperty]
    public partial bool IsDataTransferEnabled { get; set; } = true;

    [ObservableProperty]
    public partial string StaticResourceStatusSummary { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string BundledMetadataDescription { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string StaticResourceDownloadStatusText { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ObservableCollection<DownloadSummary> DownloadSummaries { get; set; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanStartStaticResourceDownload))]
    public partial bool IsDownloadingStaticResources { get; set; }

    public bool CanStartStaticResourceDownload => !IsDownloadingStaticResources;

    [ObservableProperty]
    public partial bool HasDownloadSummaries { get; set; }

    public override void Dispose()
    {
        CancelStaticResourceDownload();
        base.Dispose();
    }

    public void RefreshStaticResourceStatus()
    {
        string metadataRoot = InstalledLocation.GetAbsolutePath("BundledMetadata");
        int metaCount = 0;
        long metaBytes = 0;
        if (Directory.Exists(metadataRoot))
        {
            foreach (string dir in Directory.EnumerateDirectories(metadataRoot))
            {
                string file = Path.Combine(dir, MetadataBundleConstants.BundleFileName);
                if (File.Exists(file))
                {
                    metaCount++;
                    metaBytes += new FileInfo(file).Length;
                }
            }
        }

        BundledMetadataDescription = metaCount > 0
            ? $"已内置 {metaCount} 种语言 Proto 元数据包（{Converters.ToFileSizeString(metaBytes)}），离线时自动回退使用。"
            : "未内置离线元数据包，启动时将按需联网获取。";

        (int total, int bundledCount, int downloadedCount, int missingCount) = StaticResource.GetStatusCounts(bundledImages.Bundle.ResourcePaths);
        int readyCount = bundledCount + downloadedCount;

        if (bundledImages.IsAvailable)
        {
            StaticResourceStatusSummary = missingCount == 0
                ? $"已内置 {bundledImages.Bundle.Count} 张图片（{readyCount}/{total} 类已就绪）· 元数据 {metaCount} 语言"
                : $"已内置 {bundledImages.Bundle.Count} 张图片（{readyCount}/{total} 类已就绪，待下载 {missingCount} 类）· 元数据 {metaCount} 语言";
        }
        else
        {
            StaticResourceStatusSummary = missingCount == 0
                ? $"已缓存 {readyCount}/{total} 类图片资源 · 元数据 {metaCount} 语言"
                : $"已就绪 {readyCount}/{total} 类图片资源，待下载 {missingCount} 类 · 元数据 {metaCount} 语言";
        }

        if (IsDownloadingStaticResources)
        {
            StaticResourceDownloadStatusText = $"正在下载静态资源（剩余 {DownloadSummaries.Count} 类）...";
        }
        else if (missingCount == 0)
        {
            StaticResourceDownloadStatusText = $"全部可下载分类已就绪（随包 {bundledCount} 类 + 缓存 {downloadedCount} 类）。";
        }
        else
        {
            StaticResourceDownloadStatusText = $"随包 {bundledCount} 类，已缓存下载 {downloadedCount} 类，待下载 {missingCount} 类（共 {total} 类）。";
        }
    }

    [Command("OpenBackgroundImageFolderCommand")]
    private static async Task OpenBackgroundImageFolderAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Open background image folder", "SettingStorageViewModel.Command"));
        string folder = LocalSetting.Get(SettingKeys.BackgroundImagePath, string.Empty);
        if (string.IsNullOrEmpty(folder))
        {
            folder = HutaoRuntime.GetDataBackgroundDirectory();
        }

        await Launcher.LaunchFolderPathAsync(folder);
    }

    [Command("OpenBackgroundVideoFolderCommand")]
    private static async Task OpenBackgroundVideoFolderAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Open background video folder", "SettingStorageViewModel.Command"));
        string folder = HutaoRuntime.GetDataBackgroundDirectory();
        await Launcher.LaunchFolderPathAsync(folder);
    }

    [Command("SetDataFolderCommand")]
    private async Task SetDataFolderAsync()
    {
        if (!IsDataTransferEnabled)
        {
            return;
        }

        IsDataTransferEnabled = false;
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Set data folder path", "SettingStorageViewModel.Command"));

        try
        {
            SettingStorageSetDataFolderOperation operation = new()
            {
                FileSystemPickerInteraction = fileSystemPickerInteraction,
                ContentDialogFactory = contentDialogFactory,
                ProgressFactory = progressFactory,
                Messenger = messenger,
            };

            if (await operation.TryExecuteAsync().ConfigureAwait(false))
            {
                await taskContext.SwitchToMainThreadAsync();
                try
                {
                    AppInstance.Restart(string.Empty);
                }
                catch (COMException ex)
                {
                    SentrySdk.CaptureException(ex);
                    messenger.Send(InfoBarMessage.Warning(SH.ViewModelSettingStorageRestartFailed));
                    return;
                }

                messenger.Send(InfoBarMessage.Success(SH.ViewModelSettingSetDataFolderSuccess));
            }
        }
        finally
        {
            await taskContext.SwitchToMainThreadAsync();
            IsDataTransferEnabled = true;
        }
    }

    [Command("SaveUserDataBackupCommand")]
    private async Task SaveUserDataBackupAsync()
    {
        if (!IsDataTransferEnabled)
        {
            return;
        }

        IsDataTransferEnabled = false;
        try
        {
            if (!fileSystemPickerInteraction.PickFolder(SH.ViewPageSettingUserDataBackupHeader).TryGetValue(out string? folder))
            {
                return;
            }

            string source = HutaoRuntime.DataDirectory;
            if (UrlPath.IsEqualOrSubdirectory(source, folder))
            {
                messenger.Send(InfoBarMessage.Warning(SH.ViewModelSettingStorageBackupLocation));
                return;
            }

            string archivePath = Path.Combine(folder, $"Snap.Hutao.Backup-{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid():N}.zip");
            ContentDialog dialog = await contentDialogFactory
                .CreateForIndeterminateProgressAsync(SH.ViewModelSettingStorageBackupProgress)
                .ConfigureAwait(false);
            using (await contentDialogFactory.BlockAsync(dialog).ConfigureAwait(false))
            {
                await taskContext.SwitchToBackgroundAsync();
                UserDataTransfer.SaveBackup(source, archivePath);
            }

            messenger.Send(InfoBarMessage.Success(SH.FormatViewModelSettingStorageBackupSuccess(archivePath)));
        }
        catch (Exception ex)
        {
            messenger.Send(InfoBarMessage.Error(ex));
        }
        finally
        {
            await taskContext.SwitchToMainThreadAsync();
            IsDataTransferEnabled = true;
        }
    }

    [Command("DeleteServerCacheFolderCommand")]
    private async Task DeleteServerCacheFolderAsync()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Delete server cache folder", "SettingStorageViewModel.Command"));

        ContentDialogResult result = await contentDialogFactory.CreateForConfirmCancelAsync(
            SH.ViewModelSettingDeleteServerCacheFolderTitle,
            SH.ViewModelSettingDeleteServerCacheFolderContent)
            .ConfigureAwait(false);

        if (result is not ContentDialogResult.Primary)
        {
            return;
        }

        string cacheFolder = HutaoRuntime.GetDataServerCacheDirectory();
        if (Directory.Exists(cacheFolder))
        {
            Directory.Delete(cacheFolder, true);
        }

        if (DataFolderView is not null)
        {
            await DataFolderView.UpdateFolderSizeTimeoutAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        messenger.Send(InfoBarMessage.Success(SH.ViewModelSettingActionComplete));
    }

    [Command("RemoveDuplicateImagesCommand")]
    private async Task RemoveDuplicateImagesAsync()
    {
        ContentDialog dialog = await contentDialogFactory
            .CreateForIndeterminateProgressAsync(SH.ViewSettingImageDuplicatesProgress)
            .ConfigureAwait(false);
        using (await contentDialogFactory.BlockAsync(dialog).ConfigureAwait(false))
        {
            try
            {
                await taskContext.SwitchToBackgroundAsync();
                (int files, long bytes) = await imageCache.RemoveDuplicateFilesAsync(CancellationToken).ConfigureAwait(false);
                messenger.Send(InfoBarMessage.Success(SH.FormatViewSettingImageDuplicatesResult(files, CommunityToolkit.Common.Converters.ToFileSizeString(bytes))));
                if (CacheFolderView is not null)
                {
                    await CacheFolderView.UpdateFolderSizeTimeoutAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // The settings page was closed.
            }
            catch (Exception ex)
            {
                messenger.Send(InfoBarMessage.Error(ex));
            }
        }
    }

    [Command("DownloadStaticResourceCommand")]
    private async Task DownloadStaticResourceAsync()
    {
        if (IsDownloadingStaticResources)
        {
            return;
        }

        HashSet<string> missing = StaticResource.GetMissingCategorySet(bundledImages.Bundle.ResourcePaths);
        if (missing.Count == 0)
        {
            RefreshStaticResourceStatus();
            messenger.Send(InfoBarMessage.Information("所有静态图片资源已就绪，无需重复下载。"));
            return;
        }

        DownloadSummaries = missing
            .OrderBy(static category => category, StringComparer.OrdinalIgnoreCase)
            .Select(category => new DownloadSummary(serviceProvider, category))
            .ToObservableCollection();
        HasDownloadSummaries = DownloadSummaries.Count > 0;
        IsDownloadingStaticResources = true;
        StaticResourceDownloadStatusText = $"正在下载静态资源（剩余 {DownloadSummaries.Count} 类）...";

        bool canceled = false;
        CancellationTokenSource? downloadCtsLocal = null;
        try
        {
            downloadCtsLocal = CancellationTokenSource.CreateLinkedTokenSource(CancellationToken, XamlApplicationLifetime.ShutdownToken);
            downloadCts = downloadCtsLocal;
            CancellationToken token = downloadCtsLocal.Token;

            await Parallel.ForEachAsync((DownloadSummary[])[.. DownloadSummaries], async (summary, _) =>
            {
                if (await summary.DownloadAndExtractAsync(token).ConfigureAwait(false))
                {
                    await taskContext.SwitchToMainThreadAsync();
                    DownloadSummaries.Remove(summary);
                    StaticResourceDownloadStatusText = $"正在下载静态资源（剩余 {DownloadSummaries.Count} 类）...";
                }
            }).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            canceled = true;
        }
        finally
        {
            await taskContext.SwitchToMainThreadAsync();
            downloadCts = null;
            downloadCtsLocal?.Dispose();
            IsDownloadingStaticResources = false;
            HasDownloadSummaries = DownloadSummaries.Count > 0;
            RefreshStaticResourceStatus();
        }

        if (CacheFolderView is not null)
        {
            await CacheFolderView.UpdateFolderSizeTimeoutAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        if (XamlApplicationLifetime.Exiting || IsViewUnloaded.Value)
        {
            return;
        }

        if (DownloadSummaries.Count == 0)
        {
            messenger.Send(InfoBarMessage.Success("静态图片资源下载完成。"));
        }
        else if (canceled)
        {
            messenger.Send(InfoBarMessage.Warning($"已取消下载，尚有 {DownloadSummaries.Count} 类未完成；缺少的图片仍会在使用时按需加载。"));
        }
        else
        {
            messenger.Send(InfoBarMessage.Warning($"部分分类未下载完成（剩余 {DownloadSummaries.Count} 类），缺少的图片仍会在使用时按需加载。"));
        }
    }

    [Command("CancelStaticResourceDownloadCommand")]
    private void CancelStaticResourceDownload()
    {
        try
        {
            downloadCts?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Transfer finished and disposed the source right before cancellation arrived.
        }
    }

    [Command("ResetStaticResourceCommand")]
    private async Task ResetStaticResource()
    {
        SentrySdk.AddBreadcrumb(BreadcrumbFactory.CreateUI("Reset static resource", "SettingStorageViewModel.Command"));
        CancelStaticResourceDownload();

        ContentDialog dialog = await contentDialogFactory
            .CreateForIndeterminateProgressAsync(SH.ViewModelSettingResetStaticResourceProgress)
            .ConfigureAwait(false);

        using (await contentDialogFactory.BlockAsync(dialog).ConfigureAwait(false))
        {
            await taskContext.SwitchToBackgroundAsync();
            StaticResource.FailAll();
            try
            {
                string cacheDirectory = Path.Combine(HutaoRuntime.LocalCacheDirectory, nameof(ImageCache));
                if (Directory.Exists(cacheDirectory))
                {
                    Directory.Delete(cacheDirectory, true);
                }
            }
            catch (DirectoryNotFoundException ex)
            {
                if (!HutaoNative.IsWin32(ex.HResult, WIN32_ERROR.ERROR_PATH_NOT_FOUND))
                {
                    SentrySdk.CaptureException(ex);
                }
            }
            catch (IOException ex)
            {
                if (!HutaoNative.IsWin32(ex.HResult, WIN32_ERROR.ERROR_SHARING_VIOLATION))
                {
                    SentrySdk.CaptureException(ex);
                }
            }

            if (bundledImages.IsAvailable)
            {
                StaticResource.FulfillBundled(bundledImages.Bundle.ResourcePaths);
            }
        }

        await taskContext.SwitchToMainThreadAsync();
        DownloadSummaries = [];
        HasDownloadSummaries = false;
        RefreshStaticResourceStatus();

        if (CacheFolderView is not null)
        {
            await CacheFolderView.UpdateFolderSizeTimeoutAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
        }

        messenger.Send(InfoBarMessage.Success(SH.ViewModelSettingActionComplete));
    }
}
