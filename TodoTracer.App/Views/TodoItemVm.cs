using System.ComponentModel;
using System.Runtime.CompilerServices;
using TodoTracer.Core.Dtos;

namespace TodoTracer.App.Views;

public sealed class TodoItemVm : INotifyPropertyChanged
{
    private bool _isCompleted;

    public TodoItemVm(TodoSummaryDto dto, string listContext, bool isStrikethroughTitle = true)
    {
        Id = dto.Id;
        Title = dto.Title;
        ListContext = listContext;
        _isCompleted = dto.IsCompleted;
        IsStrikethroughTitle = isStrikethroughTitle;
    }

    public Guid Id { get; }
    public string Title { get; }
    public string ListContext { get; }

    /// <summary>完成后是否使用删除线样式（统计等列表可设为 false）。</summary>
    public bool IsStrikethroughTitle { get; }

    public bool IsCompleted
    {
        get => _isCompleted;
        set
        {
            if (_isCompleted == value)
                return;
            _isCompleted = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(TitleOpacity));
        }
    }

    public double TitleOpacity => IsCompleted ? 0.55 : 1;

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
