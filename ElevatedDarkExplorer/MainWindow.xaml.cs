using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace ElevatedDarkExplorer
{
    public partial class MainWindow : Window
    {
        private readonly Stack<string> _back = new();
        private readonly Stack<string> _forward = new();

        private List<string> _clipboardPaths = new();
        private string? _currentPath;

        public MainWindow()
        {
            InitializeComponent();
            BuildTree();
        }

        private void BuildTree()
        {
            FolderTree.Items.Clear();

            foreach (var drive in DriveInfo.GetDrives().Where(d => d.IsReady))
            {
                var root = new TreeViewItem
                {
                    Header = $"{drive.Name} ({drive.DriveType})",
                    Tag = drive.RootDirectory.FullName
                };

                // Dummy child so it shows an expand arrow
                root.Items.Add(new TreeViewItem { Header = "Loading...", Tag = null });

                root.Expanded += TreeItem_Expanded;
                FolderTree.Items.Add(root);
            }
        }

        private void TreeItem_Expanded(object sender, RoutedEventArgs e)
        {
            if (sender is not TreeViewItem item) return;

            // If already loaded
            if (item.Items.Count == 1 && item.Items[0] is TreeViewItem dummy && dummy.Tag == null)
            {
                item.Items.Clear();

                var path = item.Tag as string;
                if (string.IsNullOrWhiteSpace(path)) return;

                try
                {
                    foreach (var dir in Directory.GetDirectories(path))
                    {
                        var di = new DirectoryInfo(dir);

                        // skip hidden/system to reduce noise; remove if you want full parity
                        if ((di.Attributes & FileAttributes.Hidden) != 0) continue;

                        var child = new TreeViewItem
                        {
                            Header = di.Name,
                            Tag = di.FullName
                        };
                        child.Items.Add(new TreeViewItem { Header = "Loading...", Tag = null });
                        child.Expanded += TreeItem_Expanded;

                        item.Items.Add(child);
                    }
                }
                catch
                {
                    // access denied or other errors — ignore for now
                }
            }
        }

        private void FolderTree_SelectedItemChanged(object sender, RoutedPropertyChangedEventArgs<object> e)
        {
            if (FolderTree.SelectedItem is not TreeViewItem item) return;
            var path = item.Tag as string;
            if (string.IsNullOrWhiteSpace(path)) return;

            NavigateTo(path, pushHistory: true);
        }

        private void NavigateTo(string path, bool pushHistory)
        {
            if (!Directory.Exists(path)) return;

            if (pushHistory && _currentPath != null)
            {
                _back.Push(_currentPath);
                _forward.Clear();
            }

            _currentPath = path;
            AddressBar.Text = path;

            LoadDirectory(path);
        }

        private void LoadDirectory(string path)
        {
            try
            {
                var items = new List<FileItem>();

                foreach (var dir in Directory.GetDirectories(path))
                {
                    var di = new DirectoryInfo(dir);
                    if ((di.Attributes & FileAttributes.Hidden) != 0) continue;

                    items.Add(new FileItem
                    {
                        Name = di.Name,
                        FullPath = di.FullName,
                        Type = "Folder",
                        SizeText = "",
                        Modified = di.LastWriteTime.ToString("g")
                    });
                }

                foreach (var file in Directory.GetFiles(path))
                {
                    var fi = new FileInfo(file);
                    if ((fi.Attributes & FileAttributes.Hidden) != 0) continue;

                    items.Add(new FileItem
                    {
                        Name = fi.Name,
                        FullPath = fi.FullName,
                        Type = fi.Extension.Length > 0 ? fi.Extension.ToUpperInvariant() + " File" : "File",
                        SizeText = FormatBytes(fi.Length),
                        Modified = fi.LastWriteTime.ToString("g")
                    });
                }

                FileList.ItemsSource = items.OrderBy(i => i.Type != "Folder").ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static string FormatBytes(long bytes)
        {
            string[] suffix = { "B", "KB", "MB", "GB", "TB" };
            double v = bytes;
            int i = 0;
            while (v >= 1024 && i < suffix.Length - 1)
            {
                v /= 1024;
                i++;
            }
            return v.ToString(v >= 10 ? "0" : "0.0", CultureInfo.InvariantCulture) + " " + suffix[i];
        }

        // Toolbar
        private void Back_Click(object sender, RoutedEventArgs e)
        {
            if (_back.Count == 0) return;
            if (_currentPath != null) _forward.Push(_currentPath);
            var prev = _back.Pop();
            NavigateTo(prev, pushHistory: false);
        }

        private void Forward_Click(object sender, RoutedEventArgs e)
        {
            if (_forward.Count == 0) return;
            if (_currentPath != null) _back.Push(_currentPath);
            var next = _forward.Pop();
            NavigateTo(next, pushHistory: false);
        }

        private void Refresh_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPath != null) LoadDirectory(_currentPath);
        }

        private void AddressBar_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key != Key.Enter) return;
            var path = AddressBar.Text.Trim('"', ' ');
            NavigateTo(path, pushHistory: true);
        }

        // Double click to open / navigate
        private void FileList_DoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (FileList.SelectedItem is not FileItem item) return;

            if (item.Type == "Folder")
            {
                NavigateTo(item.FullPath, pushHistory: true);
            }
            else
            {
                TryOpen(item.FullPath);
            }
        }

        // Context menu ops
        private void Open_Click(object sender, RoutedEventArgs e)
        {
            if (FileList.SelectedItem is not FileItem item) return;
            if (item.Type == "Folder") NavigateTo(item.FullPath, pushHistory: true);
            else TryOpen(item.FullPath);
        }

        private void Copy_Click(object sender, RoutedEventArgs e)
        {
            var selected = FileList.SelectedItems.Cast<FileItem>().Select(i => i.FullPath).ToList();
            if (selected.Count == 0 && FileList.SelectedItem is FileItem one) selected = new List<string> { one.FullPath };
            _clipboardPaths = selected;
        }

        private void Paste_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPath == null || _clipboardPaths.Count == 0) return;

            try
            {
                foreach (var src in _clipboardPaths)
                {
                    var name = Path.GetFileName(src.TrimEnd(Path.DirectorySeparatorChar));
                    var dest = Path.Combine(_currentPath, name);

                    if (Directory.Exists(src))
                        CopyDirectory(src, dest);
                    else if (File.Exists(src))
                        File.Copy(src, dest, overwrite: false);
                }

                LoadDirectory(_currentPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Paste failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static void CopyDirectory(string sourceDir, string destDir)
        {
            Directory.CreateDirectory(destDir);

            foreach (var file in Directory.GetFiles(sourceDir))
            {
                var dest = Path.Combine(destDir, Path.GetFileName(file));
                File.Copy(file, dest, overwrite: false);
            }

            foreach (var dir in Directory.GetDirectories(sourceDir))
            {
                var dest = Path.Combine(destDir, Path.GetFileName(dir));
                CopyDirectory(dir, dest);
            }
        }

        private void Rename_Click(object sender, RoutedEventArgs e)
        {
            if (FileList.SelectedItem is not FileItem item) return;

            var input = Microsoft.VisualBasic.Interaction.InputBox(
                "Enter new name:", "Rename", item.Name);

            if (string.IsNullOrWhiteSpace(input) || input == item.Name) return;

            try
            {
                var parent = Path.GetDirectoryName(item.FullPath);
                if (parent == null) return;

                var newPath = Path.Combine(parent, input);

                if (item.Type == "Folder") Directory.Move(item.FullPath, newPath);
                else File.Move(item.FullPath, newPath);

                if (_currentPath != null) LoadDirectory(_currentPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Rename failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void Delete_Click(object sender, RoutedEventArgs e)
        {
            var selected = FileList.SelectedItems.Cast<FileItem>().ToList();
            if (selected.Count == 0 && FileList.SelectedItem is FileItem one) selected = new List<FileItem> { one };
            if (selected.Count == 0) return;

            var confirm = MessageBox.Show(this,
                $"Delete {selected.Count} item(s)? This is permanent in this simple MVP.",
                "Confirm Delete",
                MessageBoxButton.YesNo,
                MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes) return;

            try
            {
                foreach (var item in selected)
                {
                    if (item.Type == "Folder")
                        Directory.Delete(item.FullPath, recursive: true);
                    else
                        File.Delete(item.FullPath);
                }

                if (_currentPath != null) LoadDirectory(_currentPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Delete failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void NewFolder_Click(object sender, RoutedEventArgs e)
        {
            if (_currentPath == null) return;

            var name = Microsoft.VisualBasic.Interaction.InputBox(
                "Folder name:", "New Folder", "New Folder");

            if (string.IsNullOrWhiteSpace(name)) return;

            try
            {
                var path = Path.Combine(_currentPath, name);
                Directory.CreateDirectory(path);
                LoadDirectory(_currentPath);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, ex.Message, "Create folder failed", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private static void TryOpen(string path)
        {
            try
            {
                // Use shell open
                var psi = new System.Diagnostics.ProcessStartInfo(path)
                {
                    UseShellExecute = true
                };
                System.Diagnostics.Process.Start(psi);
            }
            catch
            {
                // ignore
            }
        }
    }

    public class FileItem
    {
        public string Name { get; set; } = "";
        public string FullPath { get; set; } = "";
        public string Type { get; set; } = "";
        public string SizeText { get; set; } = "";
        public string Modified { get; set; } = "";
    }
}
