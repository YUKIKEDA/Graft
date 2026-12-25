using System.Collections;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using SampleApp.Core.Models;

namespace SampleWpfApp.ViewModels;

public sealed class DataPointRowViewModel : INotifyPropertyChanged, INotifyDataErrorInfo
{
    private readonly Dictionary<string, List<string>> _errors = [];

    private int _id;
    private double _x1;
    private double _x2;
    private double _y;
    private bool _isActive = true;
    private string _label = string.Empty;
    private string _notes = string.Empty;

    public DataPointRowViewModel() { }

    public DataPointRowViewModel(DataPoint model)
    {
        _id = model.Id;
        _x1 = model.X1;
        _x2 = model.X2;
        _y = model.Y;
        _isActive = model.IsActive;
        _label = model.Label;
        _notes = model.Notes;
        ValidateCoordinate(nameof(X1), _x1);
        ValidateCoordinate(nameof(X2), _x2);
        ValidateFinite(nameof(Y), _y);
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public event EventHandler<DataErrorsChangedEventArgs>? ErrorsChanged;

    public int Id
    {
        get => _id;
        set
        {
            if (SetField(ref _id, value))
            {
                OnPropertyChanged(nameof(AutomationId));
            }
        }
    }

    public double X1
    {
        get => _x1;
        set
        {
            if (SetField(ref _x1, value))
            {
                ValidateCoordinate(nameof(X1), value);
            }
        }
    }

    public double X2
    {
        get => _x2;
        set
        {
            if (SetField(ref _x2, value))
            {
                ValidateCoordinate(nameof(X2), value);
            }
        }
    }

    public double Y
    {
        get => _y;
        set
        {
            if (SetField(ref _y, value))
            {
                ValidateFinite(nameof(Y), value);
            }
        }
    }

    public bool IsActive
    {
        get => _isActive;
        set => SetField(ref _isActive, value);
    }

    public string Label
    {
        get => _label;
        set => SetField(ref _label, value ?? string.Empty);
    }

    public string Notes
    {
        get => _notes;
        set => SetField(ref _notes, value ?? string.Empty);
    }

    public string AutomationId => $"DataRow_{Id}";

    public bool HasErrors => _errors.Count > 0;

    public IEnumerable GetErrors(string? propertyName)
    {
        if (string.IsNullOrEmpty(propertyName))
        {
            return _errors.Values.SelectMany(list => list).ToArray();
        }

        return _errors.TryGetValue(propertyName, out var list) ? list.ToArray() : Array.Empty<string>();
    }

    public DataPoint ToModel()
    {
        return new DataPoint(Id, X1, X2, Y, IsActive, Label, Notes);
    }

    private void ValidateCoordinate(string propertyName, double value)
    {
        var messages = new List<string>();
        if (!double.IsFinite(value))
        {
            messages.Add($"{propertyName} must be a finite number.");
        }
        else if (Math.Abs(value) > 1000.0)
        {
            messages.Add($"{propertyName} must be within [-1000, 1000].");
        }

        SetErrors(propertyName, messages);
    }

    private void ValidateFinite(string propertyName, double value)
    {
        var messages = new List<string>();
        if (!double.IsFinite(value))
        {
            messages.Add($"{propertyName} must be a finite number.");
        }

        SetErrors(propertyName, messages);
    }

    private void SetErrors(string propertyName, List<string> messages)
    {
        if (messages.Count == 0)
        {
            if (_errors.Remove(propertyName))
            {
                ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
                OnPropertyChanged(nameof(HasErrors));
            }

            return;
        }

        _errors[propertyName] = messages;
        ErrorsChanged?.Invoke(this, new DataErrorsChangedEventArgs(propertyName));
        OnPropertyChanged(nameof(HasErrors));
    }

    private bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    private void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }
}
