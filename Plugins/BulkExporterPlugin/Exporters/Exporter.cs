using BulkExporterPlugin.Models;
using Frosty.Core;
using Frosty.Core.Windows;
using FrostySdk.IO;
using FrostySdk.Managers;
using FrostySdk.Resources;
using MeshSetPlugin;
using MeshSetPlugin.Resources;
using SoundEditorPlugin;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TexturePlugin;

namespace BulkExporterPlugin.Exporters
{
    public static class Exporter
    {
        public static string[] MeshAssetTypes = { "CompositeMeshAsset", "RigidMeshAsset" };
        public static string[] SkinnedMeshAssetTypes = { "SkinnedMeshAsset" };
        public static string[] TextureAssetTypes = { "TextureAsset" };
        public static string[] AudioAssetTypes = AudioExporter.assetTypes;

        public static AssetCollection EnumerateAllAssets(string[] paths, string[] excludePaths)
        {
            for (int i = 0; i < paths.Length; i++)
                paths[i] = paths[i].Trim('/');

            for (int i = 0; i < excludePaths.Length; i++)
                excludePaths[i] = excludePaths[i].Trim('/');

            IEnumerable<EbxAssetEntry> meshes = new List<EbxAssetEntry>();
            IEnumerable<EbxAssetEntry> skinnedMeshes = new List<EbxAssetEntry>();
            IEnumerable<EbxAssetEntry> textures = new List<EbxAssetEntry>();
            IEnumerable<EbxAssetEntry> audios = new List<EbxAssetEntry>();

            FrostyTaskWindow.Show("Enumerating Assets", "Initializing...", (task) =>
            {
                task.Update("Enumerating Meshes...", 0);
                meshes = EnumerateAssets(paths, excludePaths, MeshAssetTypes);
                task.Update("Enumerating Skinned Meshes...", 25);
                skinnedMeshes = EnumerateAssets(paths, excludePaths, SkinnedMeshAssetTypes);
                task.Update("Enumerating Textures...", 50);
                textures = EnumerateAssets(paths, excludePaths, TextureAssetTypes);
                task.Update("Enumerating Audios...", 75);
                audios = EnumerateAssets(paths, excludePaths, AudioAssetTypes);
                task.Update("Done", 100);
            });

            return new AssetCollection
            {
                Meshes = meshes,
                SkinnedMeshes = skinnedMeshes,
                Textures = textures,
                Audios = audios,
            };
        }

        public static AssetCollection EnumerateAllAssets(string path) => EnumerateAllAssets(new[] { path }, Array.Empty<string>());

        public static IEnumerable<EbxAssetEntry> EnumerateAssets(string[] paths, string[] excludePaths, params string[] types)
        {
            List<EbxAssetEntry> items = new List<EbxAssetEntry>();

            foreach (var type in types)
                foreach (EbxAssetEntry entry in App.AssetManager.EnumerateEbx(type: type))
                {
                    var includes = paths.Where(path => entry.Name.StartsWith(path, StringComparison.OrdinalIgnoreCase)).ToArray();
                    var excludes = excludePaths.Where(path => entry.Name.StartsWith(path, StringComparison.OrdinalIgnoreCase)).ToArray();

                    if (excludes.Length > 0)
                    {
                        if (includes.Length == 0)
                            continue;

                        if (includes.Max(s => s.Length) < excludes.Max(s => s.Length))
                            continue;
                    }

                    if (includes.Length > 0)
                        items.Add(entry);
                }

            return items;
        }

        public static void ExportAssets(this AssetCollection assetCollection, string path, BulkExportSetting settings)
        {
            var commonPath = GetRootPath(ref assetCollection, settings);

            var assetCounts = assetCollection.GetCounts();

            int total = (settings.ExportMeshes ? assetCounts.MeshCount : 0) +
                        (settings.ExportSkinnedMeshes ? assetCounts.SkinnedMeshCount : 0) +
                        (settings.ExportTextures ? assetCounts.TextureCount : 0) +
                        (settings.ExportAudio ? assetCounts.AudioCount : 0);

            var exported = new AssetCount();

            FrostyTaskWindow.Show("Bulk Exporting Assets", "", (task) =>
            {
                App.AssetManager.SendManagerCommand("legacy", "SetCacheModeEnabled", true);

                int progress = 0;
                if (settings.ExportMeshes)
                {
                    FBXExporter exporter = new FBXExporter(task);
                    foreach (EbxAssetEntry asset in assetCollection.Meshes)
                    {
                        dynamic meshAsset = GetAsset(asset);
                        if (meshAsset == null)
                            continue;

                        ulong resRid = meshAsset.MeshSetResource;
                        ResAssetEntry rEntry = App.AssetManager.GetResEntry(resRid);
                        MeshSet meshSet = App.AssetManager.GetResAs<MeshSet>(rEntry);

                        var filePath = CreateAssetFilePath(path, commonPath, asset.Name, settings.Flatten);
                        if (filePath.EndsWith("_mesh"))
                            filePath = filePath.Substring(0, filePath.Length - 5);
                        var format = settings.MeshFormat.ToString().ToLower();
                        filePath += '.' + format;
                        EnsureDirectoryExists(filePath);

                        exporter.ExportFBX(meshAsset, filePath, settings.MeshVersion.ToString().Replace("FBX_", ""), settings.MeshScale.ToString(), settings.FlattenMesh, settings.SingleLOD, string.Empty, format, meshSet);

                        task.Update(asset.Name, (progress / (double)total) * 100.0);
                        progress++;
                        exported.MeshCount++;
                    }
                    App.Logger.Log("Bulk Exported {0} meshAssets to {1}", exported.MeshCount, path);
                }
                if (settings.ExportSkinnedMeshes)
                {
                    FBXExporter exporter = new FBXExporter(task);
                    foreach (EbxAssetEntry asset in assetCollection.SkinnedMeshes)
                    {
                        dynamic meshAsset = GetAsset(asset);
                        if (meshAsset == null)
                            continue;

                        ulong resRid = meshAsset.MeshSetResource;
                        ResAssetEntry rEntry = App.AssetManager.GetResEntry(resRid);
                        MeshSet meshSet = App.AssetManager.GetResAs<MeshSet>(rEntry);

                        var filePath = CreateAssetFilePath(path, commonPath, asset.Name, settings.Flatten);
                        if (filePath.EndsWith("_mesh"))
                            filePath = filePath.Substring(0, filePath.Length - 5);
                        var format = settings.MeshFormat.ToString().ToLower();
                        filePath += '.' + format;
                        EnsureDirectoryExists(filePath);

                        try
                        {
                            exporter.ExportFBX(meshAsset, filePath, settings.MeshVersion.ToString().Replace("FBX_", ""), settings.MeshScale.ToString(), settings.FlattenMesh, settings.SingleLOD, settings.SkeletonPath, format, meshSet);
                            exported.SkinnedMeshCount++;
                        }
                        catch (IndexOutOfRangeException)
                        {
                            App.Logger.LogError("[Skipping] Skeleton miss match for skinnedMeshAsset : {1}", asset.Name);
                        }

                        task.Update(asset.Name, (progress / (double)total) * 100.0);
                        progress++;
                    }
                    App.Logger.Log("Bulk Exported {0} skinnedMeshAssets to {1}", exported.SkinnedMeshCount, path);
                }
                if (settings.ExportTextures)
                {
                    var textureExporter = new TextureExporter();
                    foreach (EbxAssetEntry asset in assetCollection.Textures)
                    {
                        dynamic textureAsset = GetAsset(asset);
                        if (textureAsset == null)
                            continue;

                        ResAssetEntry resEntry = App.AssetManager.GetResEntry(textureAsset.Resource);
                        Texture texture = App.AssetManager.GetResAs<Texture>(resEntry);

                        var filePath = CreateAssetFilePath(path, commonPath, asset.Name, settings.Flatten);
                        var format = settings.TextureFormat.ToString().ToLower();
                        filePath += '.' + format;
                        EnsureDirectoryExists(filePath);

                        textureExporter.Export(texture, filePath, "*." + format);

                        task.Update(asset.Name, (progress / (double)total) * 100.0);
                        progress++;
                        exported.TextureCount++;
                    }
                    App.Logger.Log("Bulk Exported {0} textureAssets to {1}", exported.TextureCount, path);
                }
                if (settings.ExportAudio)
                {
                    exported.AudioCount = ExportAudioAssets(assetCollection.Audios, path, commonPath, settings, task, ref progress, total);
                    App.Logger.Log("Bulk Exported {0} audioAssets to {1}", exported.AudioCount, path);
                }

                App.AssetManager.SendManagerCommand("legacy", "FlushCache");
                App.Logger.Log("Bulk Exported total of {0} assets to {1}", exported.Total, path);
            });

        }

        #region -- Parallel audio export --

        /// <summary>
        /// Exports the audio assets on as many threads as the machine/settings allow.
        /// Every asset is decoded and written independently, so the work is fanned
        /// out with Parallel.ForEach. Assets that contain several tracks (a Harmony
        /// sample bank for example) are fanned out again per track.
        /// </summary>
        /// <returns>The number of audio assets that were exported.</returns>
        private static int ExportAudioAssets(
            IEnumerable<EbxAssetEntry> audioAssets,
            string path,
            string commonPath,
            BulkExportSetting settings,
            FrostyTaskWindow task,
            ref int progress,
            int total)
        {
            AudioExporter audioExporter = new AudioExporter();
            int threadCount = settings.AudioExportThreads > 0 ? settings.AudioExportThreads : Environment.ProcessorCount;

            // Let the thread pool reach the requested parallelism right away instead of
            // trickling new threads in one at a time.
            int workerThreads, completionPortThreads;
            ThreadPool.GetMinThreads(out workerThreads, out completionPortThreads);
            if (workerThreads < threadCount)
                ThreadPool.SetMinThreads(threadCount, completionPortThreads);

            ExportProgressReporting progressReporting = new ExportProgressReporting(task, total);
            ParallelOptions parallelOptions = new ParallelOptions { MaxDegreeOfParallelism = threadCount };

            int completed = progress;
            int audioCount = 0;

            Parallel.ForEach(audioAssets, parallelOptions, (asset) =>
            {
                try
                {
                    List<SoundDataTrack> tracks = audioExporter.EnumerateTracks(asset).ToList();
                    if (tracks.Count == 0)
                        return;

                    string filePath = CreateAssetFilePath(path, commonPath, asset.Name, settings.Flatten);

                    Action<SoundDataTrack> exportTrack = (track) =>
                    {
                        string trackPath = filePath + (tracks.Count > 1 ? '_' + track.Name : string.Empty) + ".wav";
                        EnsureDirectoryExists(trackPath);
                        audioExporter.Export(track, trackPath);
                        progressReporting.Report(asset.Name + '_' + track.Name, Thread.VolatileRead(ref completed));
                    };

                    if (tracks.Count > 1)
                    {
                        // A single asset can hold many tracks (e.g. a Harmony sample bank).
                        Parallel.ForEach(tracks, parallelOptions, exportTrack);
                    }
                    else
                    {
                        exportTrack(tracks[0]);
                    }

                    Interlocked.Increment(ref audioCount);
                    Interlocked.Increment(ref completed);
                }
                catch (Exception e)
                {
                    App.Logger.LogError("Failed to export audio asset {0}: {1}", asset.Name, e.Message);
                }
            });

            progress = completed;
            return audioCount;
        }

        #endregion

        private static dynamic GetAsset(EbxAssetEntry asset)
        {
            EbxAsset ebxAsset = App.AssetManager.GetEbx(asset);
            return (dynamic)ebxAsset.RootObject;
        }

        private static string CreateAssetFilePath(string rootPath, string commonPath, string assetName, bool flatten)
        {
            if (flatten)
                assetName = assetName.Split('/').Last();
            else
                assetName = assetName.Substring(commonPath.Length, assetName.Length - commonPath.Length);

            return rootPath + '\\' + assetName.TrimStart('/').Replace('/', '\\');
        }

        private static void EnsureDirectoryExists(string filePath)
        {
            var directory = System.IO.Path.GetDirectoryName(filePath);
            if (!Directory.Exists(directory))
                Directory.CreateDirectory(directory);
        }

        private static string GetRootPath(ref AssetCollection assetCollection, BulkExportSetting settings)
        {
            var paths = new List<string>();

            if (settings.ExportMeshes)
                paths.AddRange(assetCollection.Meshes.Select(asset => asset.Path.ToLower()));

            if (settings.ExportSkinnedMeshes)
                paths.AddRange(assetCollection.SkinnedMeshes.Select(asset => asset.Path.ToLower()));

            if (settings.ExportAudio)
                paths.AddRange(assetCollection.Audios.Select(asset => asset.Path.ToLower()));

            if (settings.ExportTextures)
                paths.AddRange(assetCollection.Textures.Select(asset => asset.Path.ToLower()));

            var commonPath = LongestCommonPrefix(paths);

            return commonPath.Trim('/');
        }

        private static string LongestCommonPrefix(IEnumerable<string> strings)
        {
            if (!strings.Any())
                return "";

            string first = strings.First();
            int commonPrefixLength = 0;

            foreach (char c in first)
            {
                if (strings.All(s => s.Length > commonPrefixLength && s[commonPrefixLength] == c))
                    commonPrefixLength++;
                else
                    break;
            }

            return first.Substring(0, commonPrefixLength);
        }
    }
}
