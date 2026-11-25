using Android.Content;
using Android.Media;
using Android.OS.Storage;
using Android.Provider;
using MusicPlayer.Models;
using MusicPlayer.Services;
using AndroidUri = Android.Net.Uri;
using Environment = Android.OS.Environment;

namespace MusicPlayer.Platforms.Android;

/// <inheritdoc cref="IMediaFiles"/>
/// <remarks>
/// Solo las llamadas a Android. Que canciones se miran y que se guarda lo decide
/// <see cref="LibraryMaintenanceService"/>. Los errores de Java se entregan como
/// <see cref="IOException"/>, que es lo que el recorrido sabe saltarse.
/// </remarks>
public sealed class AndroidMediaFiles : IMediaFiles
{
    private static Context Context => global::Android.App.Application.Context;

    /// <summary>Las raices de la memoria interna y de las tarjetas o discos USB montados.</summary>
    public IReadOnlyList<string> VolumeRoots()
    {
        var roots = new List<string>();

        try
        {
            if (Context.GetSystemService(Context.StorageService) is StorageManager manager)
            {
                foreach (var volume in manager.StorageVolumes)
                {
                    if (volume.State != Environment.MediaMounted)
                        continue;

                    // Directory es de Android 11; por debajo solo hay raiz para el volumen
                    // principal, que es el que devuelve ExternalStorageDirectory.
                    var path = OperatingSystem.IsAndroidVersionAtLeast(30)
                        ? volume.Directory?.AbsolutePath
                        : volume.IsPrimary ? Environment.ExternalStorageDirectory?.AbsolutePath : null;

                    if (!string.IsNullOrEmpty(path) && !roots.Contains(path))
                        roots.Add(path);
                }
            }
        }
        catch (Exception ex) when (ex is Java.Lang.Exception or InvalidOperationException)
        {
            // Sin lista de volumenes se escanea al menos la memoria interna.
        }

        if (roots.Count == 0 && Environment.ExternalStorageDirectory?.AbsolutePath is { } primary)
            roots.Add(primary);

        return roots;
    }

    public Task ScanPathAsync(string path)
    {
        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        MediaScannerConnection.ScanFile(Context, [path], null, new ScanListener(done));
        return done.Task;
    }

    private sealed class ScanListener(TaskCompletionSource<bool> done)
        : Java.Lang.Object, MediaScannerConnection.IOnScanCompletedListener
    {
        public void OnScanCompleted(string? path, AndroidUri? uri) => done.TrySetResult(true);
    }

    public byte[]? ReadEmbeddedPicture(Song song)
    {
        try
        {
            using var retriever = new MediaMetadataRetriever();
            retriever.SetDataSource(Context, AndroidUri.Parse(song.ContentUri)!);
            return retriever.GetEmbeddedPicture();
        }
        catch (Java.Lang.Exception ex)
        {
            throw new IOException(ex.Message, ex);
        }
    }

    public IReadOnlyList<(string DisplayName, long Id)> ImagesUnder(string folder)
    {
        var images = new List<(string, long)>();
        var resolver = Context.ContentResolver;
        if (resolver is null)
            return images;

        string[] projection = [IBaseColumns.Id, MediaStore.IMediaColumns.DisplayName];
        var pattern = folder.TrimEnd('/') + "/%";

        try
        {
            using var cursor = resolver.Query(
                MediaStore.Images.Media.ExternalContentUri!, projection,
                $"{MediaStore.IMediaColumns.Data} LIKE ?", [pattern], null);

            if (cursor is null)
                return images;

            var idColumn = cursor.GetColumnIndex(IBaseColumns.Id);
            var nameColumn = cursor.GetColumnIndex(MediaStore.IMediaColumns.DisplayName);

            while (cursor.MoveToNext())
                images.Add((cursor.GetString(nameColumn) ?? string.Empty, cursor.GetLong(idColumn)));
        }
        catch (Java.Lang.Exception)
        {
            // Sin permiso de imagenes (Android 13+ lo pide aparte) no hay caratulas de carpeta.
        }

        return images;
    }

    public System.IO.Stream? OpenImage(long imageId)
    {
        try
        {
            var uri = ContentUris.WithAppendedId(MediaStore.Images.Media.ExternalContentUri!, imageId);
            return uri is null ? null : Context.ContentResolver?.OpenInputStream(uri);
        }
        catch (Java.Lang.Exception ex)
        {
            throw new IOException(ex.Message, ex);
        }
    }

    public FileTags ReadTags(Song song)
    {
        try
        {
            using var retriever = new MediaMetadataRetriever();
            retriever.SetDataSource(Context, AndroidUri.Parse(song.ContentUri)!);

            return new FileTags(
                retriever.ExtractMetadata(MetadataKey.Title),
                retriever.ExtractMetadata(MetadataKey.Artist),
                retriever.ExtractMetadata(MetadataKey.Albumartist),
                retriever.ExtractMetadata(MetadataKey.Album),
                retriever.ExtractMetadata(MetadataKey.Composer),
                retriever.ExtractMetadata(MetadataKey.CdTrackNumber),
                retriever.ExtractMetadata(MetadataKey.Year),
                retriever.ExtractMetadata(MetadataKey.Date));
        }
        catch (Java.Lang.Exception ex)
        {
            throw new IOException(ex.Message, ex);
        }
    }

    public System.IO.Stream? OpenAudio(Song song)
    {
        try
        {
            var uri = AndroidUri.Parse(song.ContentUri);
            return uri is null ? null : Context.ContentResolver?.OpenInputStream(uri);
        }
        catch (Java.Lang.Exception ex)
        {
            throw new IOException(ex.Message, ex);
        }
    }
}
