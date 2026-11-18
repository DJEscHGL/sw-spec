using System;
using System.Windows.Input;

namespace SWSpec.UI.ViewModels;

/// <summary>
/// Реализация команды ICommand для связывания действий пользовательского интерфейса с методами ViewModel без параметров.
/// </summary>
public class RelayCommand : ICommand
{
    private readonly Action<object?> _execute;
    private readonly Predicate<object?>? _canExecute;

    /// <summary>
    /// Создает экземпляр команды с действием без параметров.
    /// </summary>
    /// <param name="execute">Действие, выполняемое командой.</param>
    /// <param name="canExecute">Предикат доступности команды (null — всегда доступна).</param>
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = _ => execute();
        _canExecute = canExecute != null ? _ => canExecute() : null;
    }

    /// <summary>
    /// Создает экземпляр команды с действием, принимающим параметр object?.
    /// </summary>
    /// <param name="execute">Действие, выполняемое командой.</param>
    /// <param name="canExecute">Предикат доступности команды.</param>
    public RelayCommand(Action<object?> execute, Predicate<object?>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
    }

    /// <summary>
    /// Событие изменения условий выполнения команды (транслируется через CommandManager WPF).
    /// </summary>
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    /// <summary>
    /// Проверяет, может ли команда выполняться в текущем состоянии.
    /// </summary>
    public bool CanExecute(object? parameter)
    {
        return _canExecute == null || _canExecute(parameter);
    }

    /// <summary>
    /// Выполняет действие команды.
    /// </summary>
    public void Execute(object? parameter)
    {
        _execute(parameter);
    }

    /// <summary>
    /// Принудительно инициирует опрос доступности команды.
    /// </summary>
    public void RaiseCanExecuteChanged()
    {
        CommandManager.InvalidateRequerySuggested();
    }
}

/// <summary>
/// Типизированная реализация команды ICommand для передачи параметра заданного типа T.
/// </summary>
/// <typeparam name="T">Тип параметра команды.</typeparam>
public class RelayCommand<T> : ICommand
{
    private readonly Action<T?> _execute;
    private readonly Predicate<T?>? _canExecute;

    /// <summary>
    /// Создает экземпляр типизированной команды.
    /// </summary>
    /// <param name="execute">Действие, принимающее параметр типа T.</param>
    /// <param name="canExecute">Предикат доступности команды с параметром типа T.</param>
    public RelayCommand(Action<T?> execute, Predicate<T?>? canExecute = null)
    {
        ArgumentNullException.ThrowIfNull(execute);
        _execute = execute;
        _canExecute = canExecute;
    }

    /// <summary>
    /// Событие изменения условий выполнения команды.
    /// </summary>
    public event EventHandler? CanExecuteChanged
    {
        add => CommandManager.RequerySuggested += value;
        remove => CommandManager.RequerySuggested -= value;
    }

    /// <summary>
    /// Проверяет, может ли команда выполняться с данным параметром.
    /// </summary>
    public bool CanExecute(object? parameter)
    {
        if (_canExecute == null)
        {
            return true;
        }

        if (parameter == null && typeof(T).IsValueType && Nullable.GetUnderlyingType(typeof(T)) == null)
        {
            return false;
        }

        return _canExecute((T?)parameter);
    }

    /// <summary>
    /// Выполняет действие типизированной команды.
    /// </summary>
    public void Execute(object? parameter)
    {
        _execute((T?)parameter);
    }

    /// <summary>
    /// Принудительно инициирует опрос доступности команды.
    /// </summary>
    public void RaiseCanExecuteChanged()
    {
        CommandManager.InvalidateRequerySuggested();
    }
}
