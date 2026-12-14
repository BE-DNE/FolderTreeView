// WPF projects do not import System.IO implicitly (it clashes with System.Windows.Shapes.Path in XAML code-behind).
global using System.IO;
global using Path = System.IO.Path;
