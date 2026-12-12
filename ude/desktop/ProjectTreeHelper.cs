using System;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Era.Ude.Core;

namespace Era.Ude.Desktop
{
    public static class ProjectTreeHelper
    {
        public static void PopulateTree(TreeView tree, string workspaceRoot)
        {
            if (tree == null)
            {
                throw new ArgumentNullException("tree");
            }

            tree.Items.Clear();
            if (string.IsNullOrEmpty(workspaceRoot) || !Directory.Exists(workspaceRoot))
            {
                return;
            }

            ImageSource eraIcon = TryLoadIcon(workspaceRoot, "era-logo-32.png");
            WorkspaceEntry rootEntry = EraWorkspaceService.ScanWorkspace(workspaceRoot);
            TreeViewItem rootItem = BuildNode(rootEntry, eraIcon);
            rootItem.IsExpanded = true;
            tree.Items.Add(rootItem);
        }

        public static ImageSource TryLoadIcon(string workspaceRoot, string assetFileName)
        {
            string path = ResolveAssetPath(workspaceRoot, assetFileName);
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                return null;
            }

            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.EndInit();
                bitmap.Freeze();
                return bitmap;
            }
            catch (Exception)
            {
                return null;
            }
        }

        public static string ResolveAssetPath(string workspaceRoot, string assetFileName)
        {
            if (string.IsNullOrEmpty(assetFileName))
            {
                return null;
            }

            string cur = string.IsNullOrEmpty(workspaceRoot) ? Environment.CurrentDirectory : Path.GetFullPath(workspaceRoot);
            for (int depth = 0; depth < 4 && !string.IsNullOrEmpty(cur); depth++)
            {
                string candidate = Path.Combine(cur, Path.Combine("assets", Path.Combine("icons", assetFileName)));
                if (File.Exists(candidate))
                {
                    return candidate;
                }
                DirectoryInfo parent = Directory.GetParent(cur);
                cur = parent != null ? parent.FullName : null;
            }

            string baseCandidate = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Path.Combine("..", Path.Combine("..", Path.Combine("assets", Path.Combine("icons", assetFileName)))));
            if (File.Exists(baseCandidate))
            {
                return Path.GetFullPath(baseCandidate);
            }

            return null;
        }

        private static TreeViewItem BuildNode(WorkspaceEntry entry, ImageSource eraIcon)
        {
            var item = new TreeViewItem();
            item.Header = BuildNodeHeader(entry, eraIcon);
            item.Tag = entry;
            item.IsExpanded = entry.RelativePath.Length == 0 ||
                              string.Equals(entry.Name, "examples", StringComparison.OrdinalIgnoreCase);

            for (int i = 0; i < entry.Children.Count; i++)
            {
                item.Items.Add(BuildNode(entry.Children[i], eraIcon));
            }
            return item;
        }

        private static object BuildNodeHeader(WorkspaceEntry entry, ImageSource eraIcon)
        {
            bool isEraSource = !entry.IsDirectory &&
                               string.Equals(Path.GetExtension(entry.Name), ".era", StringComparison.OrdinalIgnoreCase);
            if (!isEraSource || eraIcon == null)
            {
                return entry.IsDirectory ? ("[dir] " + entry.Name) : entry.Name;
            }

            var row = new StackPanel
            {
                Orientation = Orientation.Horizontal
            };
            row.Children.Add(new Image
            {
                Source = eraIcon,
                Width = 16,
                Height = 16,
                Margin = new Thickness(0, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            });
            row.Children.Add(new TextBlock
            {
                Text = entry.Name,
                VerticalAlignment = VerticalAlignment.Center
            });
            return row;
        }
    }
}
