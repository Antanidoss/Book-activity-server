using System.Diagnostics;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace BookActivity.Domain.Test;

internal sealed class SqlCapture : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object>>, IDisposable
{
    private readonly string _database;
    private readonly List<IDisposable> _subscriptions = new();
    private readonly IDisposable _all;
    public List<string> Commands { get; } = new();

    public Action<CommandExecutedEventData> OnCommand
    {
        get; init;
    }

    public SqlCapture(string database)
    {
        _database = database;
        _all = DiagnosticListener.AllListeners.Subscribe(this);
    }

    public void OnNext(DiagnosticListener listener)
    {
        if (listener.Name == "Microsoft.EntityFrameworkCore")
            _subscriptions.Add(listener.Subscribe(this));
    }

    public void OnNext(KeyValuePair<string, object> value)
    {
        if (value.Value is CommandExecutedEventData data && data.Command.Connection?.Database == _database)
        {
            Commands.Add(data.Command.CommandText);
            OnCommand?.Invoke(data);
        }
    }

    public void OnCompleted()
    {
    }

    public void OnError(Exception error)
    {
    }

    public void Dispose()
    {
        _all.Dispose();
        foreach (var subscription in _subscriptions)
            subscription.Dispose();
    }
}
