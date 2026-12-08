using System;
using Avalonia.Threading;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Collections.Generic;
using System.Threading;
using AssetsManager.Services.Audio;
using AssetsManager.Views.Models.Audio;
using AssetsManager.Views.Models.Wad;
using AssetsManager.Services.Core;
using AssetsManager.Services.Hashes;
using AssetsManager.Views.Models.Explorer;
using AssetsManager.Views.Models.Settings;
using AssetsManager.Utils.Framework;

namespace AssetsManager.Services.Explorer.Tree
{
    public class TreeBuilderService
    {
        private readonly WadNodeLoaderService _wadNodeLoaderService;
        private readonly HashResolverService _hashResolverService;
        private readonly LogService _logService;
        private readonly AudioBankLinkerService _audioBankLinkerService;
        private readonly WadContentProvider _wadContentProvider;
        private readonly AudioBankService _audioBankService;

        public TreeBuilderService(
            WadNodeLoaderService wadNodeLoaderService, 
            HashResolverService hashResolverService, 
            LogService logService,
            AudioBankLinkerService audioBankLinkerService,
            WadContentProvider wadContentProvider,
            AudioBankService audioBankService)
        {
            _wadNodeLoaderService = wadNodeLoaderService;
            _hashResolverService = hashResolverService;
            _logService = logService;
            _audioBankLinkerService = audioBankLinkerService;
            _wadContentProvider = wadContentProvider;
            _audioBankService = audioBankService;
        }

        public async Task<ObservableRangeCollection<FileSystemNodeModel>> BuildWadTreeAsync(string rootPath, CancellationToken cancellationToken, PreferredDirectory preferredDirectory = PreferredDirectory.All, Action<string> onScanningProgress = null, Action<string> onMountingProgress = null)
        {
            var rootNodes = new ObservableRangeCollection<FileSystemNodeModel>();

            if (preferredDirectory == PreferredDirectory.All || preferredDirectory == PreferredDirectory.Game)
            {
                string gamePath = Path.Combine(rootPath, "Game");
                if (Directory.Exists(gamePath))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var gameNode = new FileSystemNodeModel(gamePath);
                    rootNodes.Add(gameNode);
                    await _wadNodeLoaderService.EnsureAllChildrenLoadedAsync(gameNode, rootPath, cancellationToken, onScanningProgress, onMountingProgress);
                }
            }

            if (preferredDirectory == PreferredDirectory.All || preferredDirectory == PreferredDirectory.Plugins)
            {
                string pluginsPath = Path.Combine(rootPath, "Plugins");
                if (Directory.Exists(pluginsPath))
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    var pluginsNode = new FileSystemNodeModel(pluginsPath);
                    rootNodes.Add(pluginsNode);
                    await _wadNodeLoaderService.EnsureAllChildrenLoadedAsync(pluginsNode, rootPath, cancellationToken, onScanningProgress, onMountingProgress);
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            for (int i = rootNodes.Count - 1; i >= 0; i--)
            {
                if (!PruneEmptyDirectories(rootNodes[i]))
                {
                    rootNodes.RemoveAt(i);
                }
            }

            return rootNodes;
        }

        public async Task<ObservableRangeCollection<FileSystemNodeModel>> BuildDirectoryTreeAsync(string rootPath, CancellationToken cancellationToken, Action<string> onScanningProgress = null, Action<string> onMountingProgress = null)
        {
            var nodes = await _wadNodeLoaderService.LoadDirectoryAsync(rootPath, cancellationToken, onScanningProgress, onMountingProgress);
            return new ObservableRangeCollection<FileSystemNodeModel>(nodes);
        }

        public async Task<(ObservableRangeCollection<FileSystemNodeModel> Nodes, string NewLolPath, string OldLolPath)> BuildTreeFromBackupAsync(string jsonPath, bool isSortingEnabled, CancellationToken cancellationToken)
        {
            return await Task.Run(async () =>
            {
                var (nodes, newLolPath, oldLolPath) = await _wadNodeLoaderService
                    .LoadFromBackupAsync(jsonPath, isSortingEnabled, cancellationToken)
                    .ConfigureAwait(false);
                return (new ObservableRangeCollection<FileSystemNodeModel>(nodes), newLolPath, oldLolPath);
            }, cancellationToken);
        }

        private static Task RunOnUiThreadAsync(Action action)
        {
            if (Dispatcher.UIThread.CheckAccess())
            {
                action();
                return Task.CompletedTask;
            }
            return Dispatcher.UIThread.InvokeAsync(action).GetTask();
        }

        public async Task ExpandAudioBankAsync(FileSystemNodeModel clickedNode, ObservableRangeCollection<FileSystemNodeModel> rootNodes, string currentRootPath, string newLolPath = null, string oldLolPath = null)
        {
            try
            {
                var linkedBank = await _audioBankLinkerService.LinkAudioBankAsync(clickedNode, rootNodes, currentRootPath);
                if (linkedBank == null)
                {
                    await RunOnUiThreadAsync(() => clickedNode?.Children.Clear());
                    return; // Errors are logged by the service
                }

                // Read other file data from the WAD in parallel (3 independent I/O operations).
                var eventsTask = linkedBank.EventsBnkNode != null ? _wadContentProvider.GetVirtualFileBytesAsync(linkedBank.EventsBnkNode) : Task.FromResult<byte[]>(null);
                var wpkTask = linkedBank.WpkNode != null ? _wadContentProvider.GetVirtualFileBytesAsync(linkedBank.WpkNode) : Task.FromResult<byte[]>(null);
                var audioBnkTask = linkedBank.AudioBnkNode != null ? _wadContentProvider.GetVirtualFileBytesAsync(linkedBank.AudioBnkNode) : Task.FromResult<byte[]>(null);

                await Task.WhenAll(eventsTask, wpkTask, audioBnkTask);
                var eventsData = eventsTask.Result;
                byte[] wpkData = wpkTask.Result;
                byte[] audioBnkFileData = audioBnkTask.Result;

                List<AudioEventNode> audioTree;
                if (linkedBank.BinData != null)
                {
                    // BIN-based parsing (Champions, Maps)
                    if (wpkData != null)
                    {
                        audioTree = _audioBankService.ParseAudioBank(wpkData, audioBnkFileData, eventsData, linkedBank.BinData, linkedBank.BaseName);
                    }
                    else
                    {
                        audioTree = _audioBankService.ParseSfxAudioBank(audioBnkFileData, eventsData, linkedBank.BinData, linkedBank.BaseName);
                    }
                }
                else
                {
                    // Generic parsing (no BIN file)
                    audioTree = _audioBankService.ParseGenericAudioBank(wpkData, audioBnkFileData, eventsData);
                }

                // 5. Populate the tree view with the results.
                await RunOnUiThreadAsync(() =>
                {
                    clickedNode.Children.Clear();

                    // Determine the absolute source WAD path for the child sound nodes.
                    string absoluteSourceWadPath = null;
                    bool isBackup = clickedNode.ChunkDiff != null && (!string.IsNullOrEmpty(newLolPath) || !string.IsNullOrEmpty(oldLolPath));

                    if (!isBackup)
                    {
                        absoluteSourceWadPath = clickedNode.SourceWadPath;
                    }

                    var eventNodesToAdd = new List<FileSystemNodeModel>();
                    foreach (var eventNode in audioTree)
                    {
                        if (eventNode.IsTechnicalNode) continue;

                        var newEventNode = new FileSystemNodeModel(eventNode.Name, NodeType.AudioEvent)
                        {
                            Parent = clickedNode,
                            IsTechnicalNode = eventNode.IsTechnicalNode
                        };

                        var families = new Stack<(AudioContainerNode Family, FileSystemNodeModel Parent)>();
                        for (int i = eventNode.Containers.Count - 1; i >= 0; i--)
                            families.Push((eventNode.Containers[i], newEventNode));
                        while (families.TryPop(out var family))
                        {
                            var newContainerNode = new FileSystemNodeModel(family.Family.Name, NodeType.VirtualDirectory)
                            {
                                Parent = family.Parent,
                                IsGroupingFolder = true
                            };
                            family.Parent.Children.Add(newContainerNode);
                            var containerSoundsToAdd = new List<FileSystemNodeModel>();
                            foreach (var soundNode in family.Family.Sounds)
                            {
                                containerSoundsToAdd.Add(CreateSoundNode(soundNode, newContainerNode, linkedBank, clickedNode, absoluteSourceWadPath));
                            }
                            newContainerNode.Children.AddRange(containerSoundsToAdd);
                            for (int i = family.Family.Containers.Count - 1; i >= 0; i--)
                                families.Push((family.Family.Containers[i], newContainerNode));
                        }

                        // Add remaining root-level sounds of the event (if any)
                        var soundNodesToAdd = new List<FileSystemNodeModel>();
                        foreach (var soundNode in eventNode.Sounds)
                        {
                            soundNodesToAdd.Add(CreateSoundNode(soundNode, newEventNode, linkedBank, clickedNode, absoluteSourceWadPath));
                        }
                        newEventNode.Children.AddRange(soundNodesToAdd);
                        eventNodesToAdd.Add(newEventNode);
                    }
                    clickedNode.Children.AddRange(eventNodesToAdd);
                    clickedNode.IsExpanded = true;
                });
            }
            catch (Exception ex)
            {
                _logService?.LogError(ex, $"Failed to expand audio bank '{clickedNode?.Name}'.");
                await RunOnUiThreadAsync(() =>
                {
                    if (clickedNode?.Children != null &&
                        clickedNode.Children.Count == 1 &&
                        clickedNode.Children[0].Name == "Loading...")
                    {
                        clickedNode.Children.Clear();
                    }
                });
            }
        }

        internal static FileSystemNodeModel CreateSoundNode(
            WemFileNode soundNode,
            FileSystemNodeModel parentNode,
            LinkedAudioBank linkedBank,
            FileSystemNodeModel clickedNode,
            string absoluteSourceWadPath)
        {
            var source = soundNode.Source switch
            {
                AudioSourceType.Wpk => linkedBank.WpkNode,
                AudioSourceType.EventsBnk => linkedBank.EventsBnkNode,
                _ => linkedBank.AudioBnkNode
            } ?? clickedNode;
            return new FileSystemNodeModel(soundNode.Name, soundNode.Id, soundNode.Offset, soundNode.Size)
            {
                SourceWadPath = source.SourceWadPath ?? absoluteSourceWadPath,
                SourceChunkPathHash = source.SourceChunkPathHash,
                BackupChunkPath = source.BackupChunkPath,
                ChunkDiff = source.ChunkDiff,
                AudioSource = soundNode.Source,
                Parent = parentNode
            };
        }

        private bool PruneEmptyDirectories(FileSystemNodeModel node)
        {
            if (node.Type != NodeType.RealDirectory)
            {
                return true; // Keep files
            }

            if (node.Children == null) return false;

            for (int i = node.Children.Count - 1; i >= 0; i--)
            {
                if (!PruneEmptyDirectories(node.Children[i]))
                {
                    node.Children.RemoveAt(i);
                }
            }

            return node.Children.Any();
        }
    }
}
