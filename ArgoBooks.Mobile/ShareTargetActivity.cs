using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Android.App;
using Android.Content;
using Android.OS;
using Android.Widget;
using AndroidX.Core.Content;
using ArgoBooks.Mobile.Services;
using ArgoBooks.Mobile.UI.Platform;

namespace ArgoBooks.Mobile;

/// <summary>Takes photos and PDFs from the share sheet and "Open with", copies them into the app, then opens the app's import screen.</summary>
[Activity(
    Name = "com.argorobots.argobooks.ShareTargetActivity",
    Label = "Argo Books",
    Theme = "@style/MyTheme.Share",
    Exported = true,
    NoHistory = true,
    ExcludeFromRecents = true)]
[IntentFilter(new[] { Intent.ActionSend }, Categories = new[] { Intent.CategoryDefault }, DataMimeTypes = new[] { "image/*", "application/pdf" })]
[IntentFilter(new[] { Intent.ActionSendMultiple }, Categories = new[] { Intent.CategoryDefault }, DataMimeTypes = new[] { "image/*", "application/pdf" })]
[IntentFilter(new[] { Intent.ActionView }, Categories = new[] { Intent.CategoryDefault }, DataMimeTypes = new[] { "image/*", "application/pdf" })]
public class ShareTargetActivity : Activity
{
    protected override void OnCreate(Bundle? savedInstanceState)
    {
        base.OnCreate(savedInstanceState);
        var links = Links(Intent);
        if (links.Count == 0 || AndroidPlatform.SharedFiles is not { } inbox || ContentResolver is not { } resolver)
        {
            Finish();
            return;
        }

        var dataPath = MainApplication.Current!.DataPath;
        // The right to read these files ends when this screen closes, so they are copied first, off the screen thread.
        Task.Run(() =>
        {
            var folder = IncomingFiles.NewBatchFolder(dataPath, "shared");
            return IncomingFiles.CopyAll(resolver, links, folder);
        }).ContinueWith(task =>
        {
            var files = task.IsCompletedSuccessfully ? task.Result : [];
            if (files.Count > 0)
            {
                inbox.Add(files.Select(f => new SharedFile(f.Path, f.FileName, f.MimeType, DateTimeOffset.Now)));
                StartActivity(AppLinks.Intent(this, AppLinks.SharedFiles));
            }
            else
            {
                HeadText.UseAppLanguage(new AndroidPreferences());
                Toast.MakeText(this, HeadText.ShareTakesPhotosAndPdfs, ToastLength.Long)?.Show();
            }
            Finish();
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private static List<Android.Net.Uri> Links(Intent? intent)
    {
        var links = new List<Android.Net.Uri>();
        if (intent is null)
            return links;
        if (intent.Action == Intent.ActionView && intent.Data is { } viewed)
            links.Add(viewed);
        if (intent.ClipData is { } clip)
        {
            for (var i = 0; i < clip.ItemCount; i++)
            {
                if (clip.GetItemAt(i)?.Uri is { } uri)
                    links.Add(uri);
            }
        }

        // Some apps put the files only in the stream extra and not in the clip data.
        if (links.Count == 0)
        {
            if (IntentCompat.GetParcelableExtra(intent, Intent.ExtraStream, Java.Lang.Class.FromType(typeof(Android.Net.Uri))) is Android.Net.Uri single)
                links.Add(single);
            else if (IntentCompat.GetParcelableArrayListExtra(intent, Intent.ExtraStream, Java.Lang.Class.FromType(typeof(Android.Net.Uri))) is { } several)
                links.AddRange(several.OfType<Android.Net.Uri>());
        }
        return links.DistinctBy(u => u.ToString()).ToList();
    }
}
