namespace beinx.web.Bases;

using beinx.loc;
using beinx.shared;
using beinx.web.Modals;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Forms;
using Microsoft.Extensions.Localization;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;

public abstract class DraftAwareComponentBase<TDto, TEntity> : LocalizedComponentBase, IDisposable
{
    [Inject] protected ILogger<DraftAwareComponentBase<TDto, TEntity>> Logger { get; set; } = default!;
    [Inject] protected IJSRuntime JSRuntime { get; set; } = default!;
    [Inject] protected IDraftRepository<TDto> DraftRepository { get; set; } = default!;
    [Inject] protected DraftCoordinator Drafts { get; set; } = default!;
    [Inject] protected IStringLocalizer<InvoiceLoc> Loc { get; set; } = default!;

    [Inject] protected beinx.shared.Interfaces.IDraftReader Reader { get; set; } = default!;
    [Inject] protected NavigationManager Navigation { get; set; } = default!;
    [CascadingParameter] protected DraftGuard Guard { get; set; } = default!;

    protected List<TEntity> Items = [];
    protected bool IsLoading = true;
    protected bool IsEditing => Session != null;
    protected bool Busy;
    protected DraftState<TDto> CurrentDraft = new();
    protected DraftSession<TDto>? Session;
    protected Draft<TDto>? Recovery;
    protected bool InvalidDraft;
    protected bool HasNotice => Recovery != null || InvalidDraft;
    protected EditContext EditContext = default!;
    protected Func<Task>? RetryAction;
    protected bool PickerOpen;
    private bool disposed;
    protected virtual bool IsPicker => false;
    private HashSet<string> draftKeys = [];
    private DotNetObjectReference<DraftAwareComponentBase<TDto, TEntity>>? picker;
    public CodeListModal? codeListModal;
    private CodeListRequest? _pendingRequest;

    protected string Key(int? id) => DraftCoordinator.Key(DraftRepository.Table, id);
    protected bool HasDraft(int? id) => draftKeys.Contains(Key(id));

    protected override async Task OnInitializedAsync()
    {
        if (IsPicker)
        {
            IsLoading = false;
            return;
        }
        await LoadItemsAsync();
        if (disposed) return;
        var key = Drafts.ResumeKey;
        if (key == Key(null)) await NewItem();
        else if (key != null && Items.FirstOrDefault(i => Key(GetEntityId(i)) == key) is { } item)
            await EditItem(GetEntityId(item), GetData(item));
    }

    protected abstract Task<List<TEntity>> GetAllAsync();
    protected abstract Task DeleteAsync(int id);
    protected abstract TDto CreateNewDto();
    protected abstract TDto GetData(TEntity entity);
    protected abstract int GetEntityId(TEntity entity);

    public async Task LoadItemsAsync()
    {
        IsLoading = true;
        Items = await GetAllAsync();
        if (!IsPicker) draftKeys = await Reader.Keys();
        IsLoading = false;
        StateHasChanged();
    }

    protected Task NewItem() => EditItem(null, CreateNewDto());

    protected async Task EditItem(int? id, TDto dto)
    {
        if (Busy) return;
        Busy = true;
        EndEditing();
        CurrentDraft = new(id, dto);
        var resume = !IsPicker && Drafts.ResumeKey == Key(id);
        if (!IsPicker) Drafts.ResumeKey = null;
        try
        {
            Recovery = await DraftRepository.LoadDraftAsync(id);
            if (disposed) return;
            if (Recovery == null || resume) StartEditing(Recovery);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidDataException or NotSupportedException or FormatException or ArgumentException)
        {
            InvalidDraft = true;
        }
        catch (Exception ex)
        {
            Logger.LogWarning("Draft load failed: {Type}", ex.GetType().Name);
            RetryAction = () => EditItem(id, dto);
        }
        finally { Busy = false; }
    }

    protected void Resume() => StartEditing(Recovery);

    protected void StartEditing(Draft<TDto>? restored = null)
    {
        Session?.Dispose();
        Session = new(Drafts, DraftRepository, CurrentDraft, restored);
        CurrentDraft = Session.Working;
        Session.Updated += Refresh;
        Recovery = null;
        InvalidDraft = false;
        RetryAction = null;
        UpdateEditContext();
    }

    private void Refresh() => _ = InvokeAsync(StateHasChanged);

    protected async Task DiscardNotice()
    {
        if (Busy) return;
        Busy = true;
        if (await Drafts.Clear(DraftRepository, CurrentDraft.EntityId))
        {
            draftKeys.Remove(Key(CurrentDraft.EntityId));
            StartEditing();
        }
        else RetryAction = DiscardNotice;
        Busy = false;
    }

    protected Task Retry() => RetryAction?.Invoke() ?? Session?.Flush() ?? Task.CompletedTask;

    protected virtual void UpdateEditContext()
    {
        if (EditContext != null) EditContext.OnFieldChanged -= OnFieldChanged;
        EditContext = new EditContext(CurrentDraft.Data!);
        EditContext.OnFieldChanged += OnFieldChanged;
    }

    private void OnFieldChanged(object? sender, FieldChangedEventArgs e)
    {
        Changed(immediate: !Forms.DraftInput.IsTyping(EditContext));
        Refresh();
    }

    protected virtual void Changed(bool immediate = true)
    {
        // A failed submit validated only the previous values. Further edits,
        // including code-list and logo changes, require a fresh form submission.
        RetryAction = null;
        Session?.Touch(immediate);
    }

    protected virtual async Task CancelEdit()
    {
        if (Busy) return;
        Busy = true;
        try
        {
            if (Session != null && !await Guard.Leave(Session)) return;
            EndEditing();
            if (!IsPicker) draftKeys = await Reader.Keys();
            OnClosed();
        }
        finally { Busy = false; }
    }

    protected virtual void OnClosed() { }

    protected void ClosePicker(string modalId)
    {
        PickerOpen = false;
        _ = JSRuntime.InvokeVoidAsync("closeModalById", modalId);
        Refresh();
    }

    [JSInvokable]
    public Task CancelPicker() => InvokeAsync(async () => { await CancelEdit(); StateHasChanged(); });

    protected async Task ShowPicker(string modalId, int? id)
    {
        if (Busy || IsLoading || PickerOpen) return;
        PickerOpen = true;
        await LoadItemsAsync();
        if (disposed) return;
        if (id.HasValue && Items.FirstOrDefault(i => GetEntityId(i) == id) is { } item)
            await EditItem(id, GetData(item));
        await InvokeAsync(StateHasChanged);
        await JSRuntime.InvokeVoidAsync("openModalById", modalId, picker ??= DotNetObjectReference.Create(this));
    }

    protected async Task SaveItemAsync()
    {
        if (Busy || Session == null) return;
        Busy = true;
        try
        {
            var id = await Session.Commit();
            if (id == null)
            {
                RetryAction = SaveItemAsync;
                return;
            }
            EndEditing();
            await LoadItemsAsync();
            await OnSaved(Items.Single(i => GetEntityId(i) == id));
        }
        finally { Busy = false; }
    }

    protected virtual Task OnSaved(TEntity item) => Task.CompletedTask;

    protected async Task DeleteItemAsync(int id)
    {
        if (Busy) return;
        Busy = true;
        if (await Drafts.Enqueue(Key(id), () => DeleteAsync(id)))
        {
            Items.RemoveAll(i => GetEntityId(i) == id);
            draftKeys.Remove(Key(id));
            RetryAction = null;
        }
        else RetryAction = () => DeleteItemAsync(id);
        Busy = false;
    }

    protected void EndEditing()
    {
        Session?.Dispose();
        Session = null;
        RetryAction = null;
        Recovery = null;
        InvalidDraft = false;
        _pendingRequest = null;
        if (EditContext != null) EditContext.OnFieldChanged -= OnFieldChanged;
    }

    public virtual void HandleCodeListRequest(CodeListRequest request)
    {
        _pendingRequest = request;
        codeListModal?.Show(request.CodeList);
    }

    public virtual void HandleCodeSelected(KeyValuePair<string, string> selection)
    {
        if (_pendingRequest?.Target == null)
            return;

        var target = _pendingRequest.Target;
        var prop = target.GetType().GetProperty(_pendingRequest.PropertyName);
        if (prop != null && prop.CanWrite)
        {
            prop.SetValue(target, selection.Value);
            var field = new FieldIdentifier(target, _pendingRequest.PropertyName);
            _pendingRequest.EditContext.NotifyFieldChanged(field);
        }

        _pendingRequest = null;
        StateHasChanged();
    }

    public virtual void Dispose()
    {
        disposed = true;
        EndEditing();
        picker?.Dispose();
    }
}
