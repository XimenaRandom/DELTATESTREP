namespace DELTATEST.Services;

public sealed class DialogService
{
    private readonly Queue<DialogRequest> pending = new();
    public DialogRequest? Current { get; private set; }
    public long NavigationVersion { get; private set; }
    public event Action? Changed;

    public Task<bool> ConfirmAsync(string title, string message, string action = "Eliminar") =>
        Enqueue(new(title, message, action, "warning", true));

    public Task<bool> ShowAsync(string title, string message, string tone = "info") =>
        Enqueue(new(title, message, "Entendido", tone, false));

    private Task<bool> Enqueue(DialogRequest request)
    {
        if (Current == null) Current = request;
        else pending.Enqueue(request);
        Changed?.Invoke();
        return request.Completion.Task;
    }

    public void Resolve(Guid id, bool accepted)
    {
        if (Current?.Id != id) return;
        var completed = Current;
        Current = pending.Count > 0 ? pending.Dequeue() : null;
        completed.Completion.TrySetResult(accepted);
        Changed?.Invoke();
    }

    public void CancelAll()
    {
        NavigationVersion++;
        var cancelled = pending.ToList();
        if (Current != null) cancelled.Add(Current);
        pending.Clear(); Current = null;
        foreach (var request in cancelled) request.Completion.TrySetResult(false);
        Changed?.Invoke();
    }

    public sealed class DialogRequest(string title, string message, string action, string tone, bool confirmation)
    {
        public Guid Id { get; } = Guid.NewGuid();
        public string Title { get; } = title;
        public string Message { get; } = message;
        public string Action { get; } = action;
        public string Tone { get; } = tone;
        public bool Confirmation { get; } = confirmation;
        internal TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
