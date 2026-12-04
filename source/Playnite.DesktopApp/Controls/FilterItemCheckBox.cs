using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Playnite.DesktopApp.Controls
{
    /// <summary>
    /// Exclusion filter support (fork addition).
    /// Check box used for items in filter selection lists. It has three states, bound to
    /// SelectableItem.Selected: false = not set, true = included, null = excluded.
    /// A click cycles not set -> included -> excluded -> not set.
    /// Ctrl+click switches between excluded and not set (an included item becomes excluded).
    /// The theme's "indeterminate" glyph is replaced with an X, so no theme changes are needed
    /// for themes that use the default Marlett based check box template.
    /// </summary>
    public class FilterItemCheckBox : CheckBox
    {
        public const string IndeterminateIconPartName = "IndeterminateIcon";
        // Marlett "r" is the X glyph used by window close buttons. "b" (check mark) is used for included items.
        public const string ExcludeGlyph = "r";
        // Brush for the X while the box is not highlighted. Themes like Harmony draw the indeterminate
        // glyph in a dark color meant for a filled (highlighted) box, which is hard to see otherwise.
        public const string ExcludeGlyphBrushKey = "GlyphBrush";

        private TextBlock excludeGlyph;

        public FilterItemCheckBox()
        {
            IsThreeState = true;
        }

        protected override void OnToggle()
        {
            if ((Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
            {
                SetCurrentValue(IsCheckedProperty, IsChecked == null ? (bool?)false : null);
                return;
            }

            // Default three state cycle is false -> true -> null -> false,
            // which is exactly not set -> included -> excluded -> not set.
            base.OnToggle();
        }

        public override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            excludeGlyph = null;
            if (Template?.FindName(IndeterminateIconPartName, this) is DependencyObject icon)
            {
                excludeGlyph = FindMarlettGlyph(icon);
                if (excludeGlyph != null)
                {
                    excludeGlyph.Text = ExcludeGlyph;
                }
            }

            UpdateExcludeGlyphBrush();
        }

        protected override void OnPropertyChanged(DependencyPropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.Property == IsMouseOverProperty || e.Property == IsFocusedProperty || e.Property == IsCheckedProperty)
            {
                UpdateExcludeGlyphBrush();
            }
        }

        private void UpdateExcludeGlyphBrush()
        {
            if (excludeGlyph == null)
            {
                return;
            }

            // When hovered or focused, themes highlight the box, so keep the theme's own glyph color then.
            if (IsChecked == null && !IsMouseOver && !IsFocused)
            {
                excludeGlyph.SetResourceReference(TextBlock.ForegroundProperty, ExcludeGlyphBrushKey);
            }
            else
            {
                excludeGlyph.ClearValue(TextBlock.ForegroundProperty);
            }
        }

        private static TextBlock FindMarlettGlyph(DependencyObject element)
        {
            if (element is TextBlock text &&
                text.FontFamily?.Source?.IndexOf("Marlett", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                return text;
            }

            // Viewbox and Decorator children are not always in the visual tree before first layout,
            // so check logical content first.
            if (element is Decorator decorator && decorator.Child != null)
            {
                return FindMarlettGlyph(decorator.Child);
            }

            if (element is Panel panel)
            {
                foreach (UIElement child in panel.Children)
                {
                    var found = FindMarlettGlyph(child);
                    if (found != null)
                    {
                        return found;
                    }
                }

                return null;
            }

            if (element is Visual || element is System.Windows.Media.Media3D.Visual3D)
            {
                for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
                {
                    var found = FindMarlettGlyph(VisualTreeHelper.GetChild(element, i));
                    if (found != null)
                    {
                        return found;
                    }
                }
            }

            return null;
        }
    }
}
