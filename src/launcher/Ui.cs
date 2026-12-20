using System;
using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;

namespace Rewind
{
    // Builders for the pieces every page is made of. The looks are in Theme.xaml.
    static class Ui
    {
        public static ResourceDictionary LoadTheme()
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream("Rewind.Theme.xaml"))
                return (ResourceDictionary)XamlReader.Load(s);
        }

        public static Brush Brush(string key) { return (Brush)Application.Current.FindResource(key); }
        public static Style Style(string key) { return (Style)Application.Current.FindResource(key); }

        public static TextBlock Text(string text, string style, string brush = null)
        {
            var t = new TextBlock { Text = text, Style = Style(style) };
            if (brush != null) t.Foreground = Brush(brush);
            return t;
        }

        public static TextBlock Icon(string glyph, string brush = null, double size = 16)
        {
            var t = Text(glyph, "Icon", brush);
            t.FontSize = size;
            return t;
        }

        public static T Space<T>(T e, double left, double top, double right = 0, double bottom = 0) where T : FrameworkElement
        {
            e.Margin = new Thickness(left, top, right, bottom);
            return e;
        }

        public static StackPanel Stack(params UIElement[] items) { return Fill(new StackPanel(), items); }
        public static StackPanel Line(params UIElement[] items) { return Fill(new StackPanel { Orientation = Orientation.Horizontal }, items); }

        static StackPanel Fill(StackPanel p, UIElement[] items)
        {
            foreach (UIElement e in items) if (e != null) p.Children.Add(e);
            return p;
        }

        // Equal columns with a gap between them.
        public static Grid Columns(double gap, params FrameworkElement[] items)
        {
            var g = new Grid();
            for (int i = 0; i < items.Length; i++)
            {
                if (i > 0) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(gap) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                Grid.SetColumn(items[i], i * 2);
                g.Children.Add(items[i]);
            }
            return g;
        }

        // What stretches on the left, what has its own size on the right.
        public static Grid Sides(FrameworkElement left, FrameworkElement right, double gap = 16)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition());
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            left.VerticalAlignment = VerticalAlignment.Center;
            g.Children.Add(left);
            if (right == null) return g;
            right.VerticalAlignment = VerticalAlignment.Center;
            right.Margin = new Thickness(gap, right.Margin.Top, right.Margin.Right, right.Margin.Bottom);
            Grid.SetColumn(right, 1);
            g.Children.Add(right);
            return g;
        }

        public static Button Button(string text, Action click, string style = null, string glyph = null)
        {
            var label = new TextBlock { Text = text };
            var b = new Button { Content = glyph == null ? (UIElement)label : Line(Space(Icon(glyph, null, 14), 0, 0, 8), label) };
            if (style != null) b.Style = Style(style);
            AutomationProperties.SetName(b, text);
            b.Click += (o, e) => click();
            return b;
        }

        public static Button Link(string text, Action click) { return Button(text, click, "LinkButton"); }

        public static Border Card(UIElement content, double padding = 16)
        {
            return new Border
            {
                Background = Brush("Card"), BorderBrush = Brush("CardLine"), BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8), Padding = new Thickness(padding), Child = content,
            };
        }

        // ---- option rows ----

        // Name and explanation on the left, the control on the right.
        public sealed class Row : Border
        {
            public readonly TextBlock Title, About;
            public readonly FrameworkElement Control;
            readonly string about;

            public Row(string title, string about, FrameworkElement control)
            {
                this.about = about;
                Background = Brush("Card");
                BorderBrush = Brush("CardLine");
                BorderThickness = new Thickness(1);
                CornerRadius = new CornerRadius(8);
                Padding = new Thickness(16, 12, 16, 12);
                Margin = new Thickness(0, 0, 0, 4);
                MinHeight = 64;
                Title = Text(title, "Body");
                About = Text(about ?? "", "Caption");
                About.Visibility = about == null ? Visibility.Collapsed : Visibility.Visible;
                Control = control;
                Child = Sides(Stack(Title, About), control, 24);
                // a button is called by its own word first
                if (control != null) AutomationProperties.SetName(control, control is Button ? AutomationProperties.GetName(control) + ", " + title : title);
                if (control != null && about != null) AutomationProperties.SetHelpText(control, about);
            }

            // Off: the control is greyed and the explanation says what is missing.
            public void Enable(bool on, string why = null)
            {
                Control.IsEnabled = on;
                Title.Foreground = Brush(on ? "Ink" : "Ink2");
                About.Text = on || why == null ? about ?? "" : why;
                About.Visibility = About.Text == "" ? Visibility.Collapsed : Visibility.Visible;
            }
        }

        // Not Click: screen readers switch a box without clicking it.
        public static void OnCheck(System.Windows.Controls.Primitives.ToggleButton b, Action<bool> set)
        {
            b.Checked += (o, e) => set(true);
            b.Unchecked += (o, e) => set(false);
        }

        public static Row Toggle(string title, string about, bool on, Action<bool> set)
        {
            var c = new CheckBox { Style = Style("Switch"), IsChecked = on };
            OnCheck(c, set);
            return new Row(title, about, c);
        }

        public static Row Pick(string title, string about, string[] items, int index, Action<int> set, double width = 240)
        {
            return new Row(title, about, Combo(items, index, set, width));
        }

        public static ComboBox Combo(string[] items, int index, Action<int> set, double width)
        {
            var c = new ComboBox { Width = width };
            foreach (string i in items) c.Items.Add(i);
            c.SelectedIndex = index;
            c.SelectionChanged += (o, e) => { if (c.SelectedIndex >= 0) set(c.SelectedIndex); };
            // the wheel scrolls the page, it never changes a closed list
            c.PreviewMouseWheel += (o, e) =>
            {
                if (c.IsDropDownOpen) return;
                e.Handled = true;
                ((UIElement)VisualTreeHelper.GetParent(c)).RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
            };
            return c;
        }

        // For values where "about there" is enough; the number is always on screen.
        public static Row Slide(string title, string about, double min, double max, double step, double value, Func<double, string> show, Action<double> set, bool below = false)
        {
            var number = Text("", "Body");
            number.TextAlignment = TextAlignment.Right;
            number.Width = 76;
            number.VerticalAlignment = VerticalAlignment.Center;
            var s = new Slider { Minimum = min, Maximum = max, SmallChange = step, LargeChange = step * 2, TickFrequency = step, IsSnapToTickEnabled = true, Width = 220, Value = value };
            Action label = () => { number.Text = show(Math.Round(s.Value, 4)); AutomationProperties.SetItemStatus(s, number.Text); };
            label();
            s.ValueChanged += (o, e) => { label(); set(Math.Round(s.Value, 4)); };
            var row = new Row(title, about, below ? (FrameworkElement)number : Line(s, number));
            if (below)
            {
                // for narrow places: the slider gets a line of its own
                s.Width = double.NaN;
                s.Margin = new Thickness(0, 12, 0, 0);
                var words = (UIElement)row.Child;
                row.Child = null;
                row.Child = new StackPanel { Children = { words, s }, VerticalAlignment = VerticalAlignment.Center };
                number.IsEnabledChanged += (o, e) => s.IsEnabled = number.IsEnabled;
            }
            AutomationProperties.SetName(s, title);
            row.Control.IsEnabledChanged += (o, e) => number.Foreground = Brush(row.Control.IsEnabled ? "Ink" : "InkOff");
            return row;
        }

        // A row that opens to show more.
        public static Border Disclosure(string title, string about, Func<UIElement> content)
        {
            var more = new ContentControl { Focusable = false, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 12, 0, 0) };
            var arrow = Icon("\xE70D", "Ink2", 12);
            var b = new Button { Style = Style("QuietButton"), Content = arrow, Width = 40, Padding = new Thickness(0) };
            AutomationProperties.SetName(b, title);
            b.Click += (o, e) =>
            {
                bool open = more.Visibility != Visibility.Visible;
                if (open && more.Content == null) more.Content = content();
                more.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
                arrow.Text = open ? "\xE70E" : "\xE70D";
            };
            var card = Card(Stack(Sides(Stack(Text(title, "Body"), Text(about, "Caption")), b), more));
            card.Padding = new Thickness(16, 12, 16, 12);
            card.Margin = new Thickness(0, 0, 0, 4);
            return card;
        }

        public static RadioButton Choice(string group, UIElement content, bool on, Action chosen, string name)
        {
            var r = new RadioButton { Style = Style("Choice"), GroupName = group, Content = content, IsChecked = on };
            AutomationProperties.SetName(r, name);
            r.Checked += (o, e) => chosen();
            return r;
        }

        // A line of advice or warning, with an optional button.
        public static Border Note(string glyph, string brush, string text, Button action = null)
        {
            var t = Text(text, "Body");
            t.Margin = new Thickness(12, 0, 0, 0);
            var left = new DockPanel();
            TextBlock icon = Icon(glyph, brush);
            icon.VerticalAlignment = VerticalAlignment.Top;
            icon.Margin = new Thickness(0, 2, 0, 0);
            left.Children.Add(icon);
            left.Children.Add(t);
            Border card = Card(Sides(left, action));
            card.Padding = new Thickness(16, 12, 16, 12);
            card.Margin = new Thickness(0, 0, 0, 4);
            return card;
        }
    }
}
