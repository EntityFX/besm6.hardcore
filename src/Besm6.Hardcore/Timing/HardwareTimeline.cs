namespace Besm6.Hardcore.Timing;

/// <summary>Токен события календаря; принадлежит ровно одному экземпляру HardwareTimeline.</summary>
public readonly record struct HardwareEventToken
{
    private readonly object? _owner;

    public ulong Id { get; }

    internal HardwareEventToken(object owner, ulong id)
    {
        _owner = owner;
        Id = id;
    }

    internal bool BelongsTo(object owner) => ReferenceEquals(_owner, owner);
}

/// <summary>Ошибка callback календаря с сохранением исходной причины.</summary>
public sealed class HardwareCallbackException : Exception
{
    public HardwareInstant Time { get; }
    public HardwareEventToken Token { get; }

    internal HardwareCallbackException(HardwareInstant time, HardwareEventToken token, Exception cause)
        : base($"Hardware callback {token.Id} failed at {time.Nanoseconds} ns.", cause)
    {
        Time = time;
        Token = token;
    }
}

/// <summary>
/// Детерминированный наносекундный календарь событий.
/// События одного времени доставляются в порядке регистрации; календарь
/// не зависит от часов хоста.
/// </summary>
public sealed class HardwareTimeline
{
    private readonly record struct ScheduledEvent(ulong Time, ulong Id, Action Callback);

    private sealed class EventQueue
    {
        private ScheduledEvent[] _events = Array.Empty<ScheduledEvent>();

        internal int Count { get; private set; }
        internal ulong RootId => _events[0].Id;
        internal ulong RootTime => _events[0].Time;

        private static bool Before(in ScheduledEvent left, in ScheduledEvent right) =>
            left.Time < right.Time || left.Time == right.Time && left.Id < right.Id;

        internal void Enqueue(in ScheduledEvent entry)
        {
            if (Count == _events.Length)
                Array.Resize(ref _events, _events.Length == 0 ? 4 : checked(_events.Length * 2));

            int index = Count++;
            while (index != 0)
            {
                int parent = (index - 1) / 2;
                if (!Before(in entry, in _events[parent]))
                    break;
                _events[index] = _events[parent];
                index = parent;
            }
            _events[index] = entry;
        }

        internal ScheduledEvent Dequeue()
        {
            if (Count == 0)
                throw new InvalidOperationException("The hardware event queue is empty.");

            ScheduledEvent first = _events[0];
            int lastIndex = --Count;
            if (lastIndex != 0)
            {
                ScheduledEvent last = _events[lastIndex];
                int index = 0;
                while (index < lastIndex / 2)
                {
                    int child = index * 2 + 1;
                    if (child + 1 < lastIndex && Before(in _events[child + 1], in _events[child]))
                        child++;
                    if (!Before(in _events[child], in last))
                        break;
                    _events[index] = _events[child];
                    index = child;
                }
                _events[index] = last;
            }
            _events[lastIndex] = default;
            return first;
        }
    }

    private readonly EventQueue _queue = new();
    private readonly HashSet<ulong> _active = new();
    private readonly HashSet<ulong> _cancelled = new();
    private ulong _nextId = 1;
    private bool _advancing;

    public HardwareInstant Now { get; private set; }

    public HardwareTimeline(HardwareInstant initialTime = default) => Now = initialTime;

    public HardwareEventToken Schedule(HardwareDuration delay, Action callback) =>
        ScheduleAt(Now + delay, callback);

    public HardwareEventToken ScheduleAt(HardwareInstant time, Action callback)
    {
        ArgumentNullException.ThrowIfNull(callback);
        if (time.Nanoseconds < Now.Nanoseconds)
            throw new ArgumentOutOfRangeException(nameof(time), "Cannot schedule in the past.");

        ulong id = _nextId;
        _nextId = checked(id + 1);
        _queue.Enqueue(new ScheduledEvent(time.Nanoseconds, id, callback));
        _active.Add(id);
        return new HardwareEventToken(this, id);
    }

    public bool Cancel(HardwareEventToken token)
    {
        if (!token.BelongsTo(this) || !_active.Remove(token.Id))
            return false;

        _cancelled.Add(token.Id);
        RemoveCancelledHeads();
        return true;
    }

    private void RemoveCancelledHeads()
    {
        while (_queue.Count != 0 && _cancelled.Count != 0 && _cancelled.Remove(_queue.RootId))
            _queue.Dequeue();
    }

    public void AdvanceTo(HardwareInstant time)
    {
        if (_advancing)
            throw new InvalidOperationException("Nested hardware-time advancement is not allowed.");
        if (time.Nanoseconds < Now.Nanoseconds)
            throw new ArgumentOutOfRangeException(nameof(time), "Hardware time cannot move backward.");

        RemoveCancelledHeads();
        if (_queue.Count == 0 || _queue.RootTime > time.Nanoseconds)
        {
            Now = time;
            return;
        }

        _advancing = true;
        try
        {
            while (_queue.Count != 0)
            {
                RemoveCancelledHeads();
                if (_queue.Count == 0 || _queue.RootTime > time.Nanoseconds)
                    break;

                ScheduledEvent ev = _queue.Dequeue();
                _active.Remove(ev.Id);
                RemoveCancelledHeads();
                Now = new HardwareInstant(ev.Time);
                try
                {
                    ev.Callback();
                }
                catch (Exception cause)
                {
                    throw new HardwareCallbackException(Now, new HardwareEventToken(this, ev.Id), cause);
                }
            }
            Now = time;
        }
        finally
        {
            _advancing = false;
        }
    }
}
