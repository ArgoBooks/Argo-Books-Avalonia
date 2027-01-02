using ArgoBooks.Mobile.UI.Platform;
using Foundation;
using PhotosUI;
using UIKit;
using UniformTypeIdentifiers;

namespace ArgoBooks.Mobile.iOS.Services;

/// <summary>The system photo picker for photos and the Files picker for PDFs and images; each pick is copied into app storage.</summary>
public sealed class IosFilePicker(IAppStorage storage) : IFilePicker
{
    private const int MostPhotos = 25;

    // UIKit holds its delegates weakly, so the open picker's delegate is kept here until it closes.
    private NSObject? _delegate;

    public async Task<IReadOnlyList<PickedFile>> PickAsync(PickRequest request, CancellationToken ct = default)
    {
        var done = new TaskCompletionSource<IReadOnlyList<(string Path, string? Name)>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var folder = IncomingFileRules.NewBatchFolder(storage.DataPath, "picked");
        var shown = await MainThread.RunAsync(() =>
        {
            UIViewController picker;
            if (request.Kind == PickKind.Photos)
            {
                var configuration = new PHPickerConfiguration
                {
                    SelectionLimit = request.AllowMultiple ? MostPhotos : 1,
                    Filter = PHPickerFilter.ImagesFilter,
                    // Asks for the most compatible form, so iPhone photos usually arrive as JPEG rather than HEIC.
                    PreferredAssetRepresentationMode = PHPickerConfigurationAssetRepresentationMode.Compatible,
                };
                var photos = new PHPickerViewController(configuration);
                var callbacks = new PhotosDelegate(folder, done);
                _delegate = callbacks;
                photos.Delegate = callbacks;
                picker = photos;
            }
            else
            {
                var files = new UIDocumentPickerViewController([UTTypes.Pdf, UTTypes.Image], asCopy: true)
                {
                    AllowsMultipleSelection = request.AllowMultiple,
                };
                var callbacks = new FilesDelegate(done);
                _delegate = callbacks;
                files.Delegate = callbacks;
                picker = files;
            }
            ct.Register(() => MainThread.Run(() =>
            {
                if (done.TrySetResult([]))
                    picker.DismissViewController(true, null);
            }));
            return Screens.Present(picker);
        });

        try
        {
            var sources = shown ? await done.Task : [];
            if (sources.Count == 0)
            {
                Directory.Delete(folder, recursive: true);
                return [];
            }
            var copied = await Task.Run(() => IosIncomingFiles.CopyAll(sources, folder));
            // Every source is a copy made for this pick, by the photo loader or the Files picker.
            foreach (var (path, _) in sources)
                IosIncomingFiles.TryDelete(path);
            return copied.Select(f => new PickedFile(f.Path, f.FileName, f.MimeType, f.Length)).ToList();
        }
        finally
        {
            _delegate = null;
        }
    }

    private sealed class PhotosDelegate(string folder, TaskCompletionSource<IReadOnlyList<(string Path, string? Name)>> done)
        : PHPickerViewControllerDelegate
    {
        public override void DidFinishPicking(PHPickerViewController picker, PHPickerResult[] results)
        {
            picker.DismissViewController(true, null);
            if (results.Length == 0)
            {
                done.TrySetResult([]);
                return;
            }
            _ = Task.Run(async () =>
            {
                var picked = new List<(string Path, string? Name)>();
                for (var i = 0; i < results.Length; i++)
                {
                    if (await LoadAsync(results[i].ItemProvider, Path.Combine(folder, $".picked-{i + 1}")) is { } path)
                        picked.Add((path, results[i].ItemProvider.SuggestedName));
                }
                done.TrySetResult(picked);
            });
        }

        // The picker's file is deleted as soon as its callback returns, so it is copied inside the callback.
        private static Task<string?> LoadAsync(NSItemProvider provider, string target)
        {
            var type = provider.HasItemConformingTo(UTTypes.Jpeg.Identifier) ? UTTypes.Jpeg : UTTypes.Image;
            var loaded = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
            provider.LoadFileRepresentation(type.Identifier, (url, error) =>
            {
                try
                {
                    if (url?.Path is { } source && error is null)
                    {
                        File.Copy(source, target, overwrite: true);
                        loaded.TrySetResult(target);
                        return;
                    }
                    Log.Warn($"A picked photo could not be read: {error?.LocalizedDescription}");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    Log.Warn($"A picked photo could not be copied: {ex.Message}");
                }
                loaded.TrySetResult(null);
            });
            return loaded.Task;
        }
    }

    private sealed class FilesDelegate(TaskCompletionSource<IReadOnlyList<(string Path, string? Name)>> done) : UIDocumentPickerDelegate
    {
        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls) =>
            done.TrySetResult(urls.Select(u => u.Path).OfType<string>().Select(p => (p, (string?)Path.GetFileName(p))).ToList());

        public override void WasCancelled(UIDocumentPickerViewController controller) => done.TrySetResult([]);
    }
}
