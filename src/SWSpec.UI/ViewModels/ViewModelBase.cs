using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Базовый класс для всех ViewModel с реализацией INotifyPropertyChanged и хелперами привязки данных.
/// </summary>
public abstract class ViewModelBase : INotifyPropertyChanged
{
    /// <summary>
    /// Событие изменения свойства для уведомления XAML-биндингов.
    /// </summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Вызывает событие PropertyChanged для указанного свойства.
    /// </summary>
    /// <param name="propertyName">Имя изменившегося свойства (подставляется автоматически).</param>
    protected virtual void OnPropertyChanged([CallerMemberName] string? propertyName = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
    }

    /// <summary>
    /// Устанавливает значение поля и уведомляет подписчиков при изменении.
    /// </summary>
    /// <typeparam name="T">Тип поля.</typeparam>
    /// <param name="field">Ссылка на поле-хранилище.</param>
    /// <param name="value">Новое значение.</param>
    /// <param name="propertyName">Имя свойства (подставляется автоматически).</param>
    /// <returns>True, если значение изменилось; иначе false.</returns>
    protected virtual bool SetField<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        OnPropertyChanged(propertyName);
        return true;
    }

    /// <summary>
    /// Алиас для SetField.
    /// </summary>
    protected virtual bool SetProperty<T>(ref T field, T value, [CallerMemberName] string? propertyName = null)
        => SetField(ref field, value, propertyName);

    /// <summary>
    /// Устанавливает значение поля, вызывает действие при изменении и уведомляет подписчиков.
    /// </summary>
    /// <typeparam name="T">Тип поля.</typeparam>
    /// <param name="field">Ссылка на поле-хранилище.</param>
    /// <param name="value">Новое значение.</param>
    /// <param name="onChanged">Действие, выполняемое после присвоения значения.</param>
    /// <param name="propertyName">Имя свойства.</param>
    /// <returns>True, если значение изменилось; иначе false.</returns>
    protected virtual bool SetField<T>(ref T field, T value, Action? onChanged, [CallerMemberName] string? propertyName = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        onChanged?.Invoke();
        OnPropertyChanged(propertyName);
        return true;
    }
}
