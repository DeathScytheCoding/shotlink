using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace Shotlink.Core.Infrastructure;

/// <summary>
/// Base class that notifies clients when a property value changes.
/// </summary>
public abstract class PropertyChangedBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Raises the <see cref="PropertyChanged"/> event if the listeners are not empty.
    /// </summary>
    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    /// Checks if a property has actually changed. If it has, raises <see cref="PropertyChanged"/>.
    /// </summary>
    /// <returns><c>true</c> if the property changed; otherwise <c>false</c>.</returns>
    protected bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
            return false;

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }
}
