using System;
using System.Threading.Tasks;
using Android.Content;
using ArgoBooks.Mobile.UI.Platform;
using Microsoft.Maui.ApplicationModel.DataTransfer;
using MauiPlatform = Microsoft.Maui.ApplicationModel.Platform;

namespace ArgoBooks.Mobile.Services;

/// <summary>Hands links, numbers and addresses to other apps with plain intents, which need no package visibility queries.</summary>
public sealed class AndroidLauncher : IExternalLauncher
{
    public Task<bool> OpenUrlAsync(string url) =>
        Task.FromResult(Start(new Intent(Intent.ActionView, Android.Net.Uri.Parse(url))));

    public Task<bool> DialAsync(string phoneNumber) =>
        Task.FromResult(Start(new Intent(Intent.ActionDial, Android.Net.Uri.FromParts("tel", phoneNumber, null))));

    public Task<bool> EmailAsync(string address, string? subject = null, string? body = null)
    {
        var intent = new Intent(Intent.ActionSendto, Android.Net.Uri.FromParts("mailto", address, null));
        if (subject is not null)
            intent.PutExtra(Intent.ExtraSubject, subject);
        if (body is not null)
            intent.PutExtra(Intent.ExtraText, body);
        return Task.FromResult(Start(intent));
    }

    public Task<bool> SmsAsync(string phoneNumber, string? body = null)
    {
        var intent = new Intent(Intent.ActionSendto, Android.Net.Uri.FromParts("smsto", phoneNumber, null));
        if (body is not null)
            intent.PutExtra("sms_body", body);
        return Task.FromResult(Start(intent));
    }

    public Task<bool> OpenMapsAsync(string address) =>
        Task.FromResult(Start(new Intent(Intent.ActionView, Android.Net.Uri.Parse("geo:0,0?q=" + Android.Net.Uri.Encode(address)))));

    public async Task<bool> ShareFileAsync(string path, string mimeType, string? title = null)
    {
        try
        {
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = title ?? string.Empty,
                File = new ShareFile(path, mimeType),
            });
            return true;
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or InvalidOperationException or System.IO.IOException or ArgumentException)
        {
            return false;
        }
    }

    private static bool Start(Intent intent)
    {
        var activity = MauiPlatform.CurrentActivity;
        try
        {
            if (activity is not null)
            {
                activity.StartActivity(intent);
            }
            else
            {
                intent.AddFlags(ActivityFlags.NewTask);
                Android.App.Application.Context.StartActivity(intent);
            }
            return true;
        }
        catch (ActivityNotFoundException)
        {
            return false;
        }
    }
}
