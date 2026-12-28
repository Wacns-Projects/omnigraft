using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Markup;
using System.Windows.Threading;

namespace OmniGraft.App;

/// <summary>Binds the text of a box that is handed over once the keyboard leaves it: Text="{local:Typed WarnOfWords}". Each refresh tells every binding to read its value again, and an ordinary one would then
/// write what is saved over what is just being typed. This one waits until that is handed over or taken back. For every box that isn't handed over with each letter.</summary>
[MarkupExtensionReturnType(typeof(object))]
internal sealed class TypedExtension(string path) : MarkupExtension
{
    public override object ProvideValue(IServiceProvider services)
    {
        // In a template it is asked again for each box that is made of it.
        if ((services.GetService(typeof(IProvideValueTarget)) as IProvideValueTarget)?.TargetObject is not TextBox box) return this;
        return new Binding(path) { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus, Mode = BindingMode.TwoWay, Converter = new Keeper(box) }.ProvideValue(services);
    }

    private sealed class Keeper : IValueConverter
    {
        private readonly TextBox box;
        // What the box was given last, and what that was about, as a list can use one box for several lines.
        private string? shown;
        private object? about;
        // The text is handed over, so whatever comes of it belongs in the box: it can be written differently, or not be taken.
        private bool isHanded;
        private bool hasMissed;

        public Keeper(TextBox box)
        {
            this.box = box;
            box.TextChanged += (_, _) =>
            {
                isHanded = false;
                if (hasMissed && box.Text == shown) box.Dispatcher.BeginInvoke(DispatcherPriority.Background, CatchUp);
            };
        }

        private void CatchUp() { if (hasMissed && box.Text == shown) box.GetBindingExpression(TextBox.TextProperty)?.UpdateTarget(); }

        public object Convert(object value, Type to, object parameter, CultureInfo culture)
        {
            if (shown is not null && about == box.DataContext && !isHanded && box.Text != shown) { hasMissed = true; return Binding.DoNothing; }
            (shown, about, hasMissed) = (value as string ?? "", box.DataContext, false);
            return shown;
        }

        public object ConvertBack(object value, Type to, object parameter, CultureInfo culture)
        {
            // Taken back and left before it could catch up: nothing was changed here, and what came meanwhile stays.
            if (hasMissed && value as string == shown) return Binding.DoNothing;
            isHanded = true;
            return value;
        }
    }
}
