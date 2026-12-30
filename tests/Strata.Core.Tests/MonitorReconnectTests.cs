using CORE.Indexing;
using CORE.Plugins.Monitoring;
using Xunit;

namespace Strata.Core.Tests;

public sealed class MonitorReconnectTests
{
    private sealed class Registration(Action<MonitorHint> publish) : IDisposable
    {
        public bool Disposed { get; private set; }
        public void Send(IndexChangeKind kind) => publish(new(null, kind));
        public void Dispose() => Disposed = true;
    }

    [Fact]
    public void RetainedFailureReconnectsAndLateEventsAreIgnored()
    {
        using var registrations = new MonitorRegistrations();
        var notices = new List<MonitorHint>();
        var created = new List<Registration>();
        IDisposable Create(Action<MonitorHint> publish)
        {
            var resource = new Registration(publish);
            created.Add(resource);
            return resource;
        }
        registrations.Connect("Q:", notices.Add, Create);
        created[0].Send(IndexChangeKind.Offline);
        Assert.Single(notices);
        registrations.Retain(_ => true);
        registrations.Connect("q:", notices.Add, Create);
        Assert.True(created[0].Disposed);
        Assert.Equal(2, created.Count);
        created[0].Send(IndexChangeKind.Offline);
        created[0].Send(IndexChangeKind.Create);
        registrations.Connect("Q:", notices.Add, Create);
        Assert.Single(notices);
        Assert.Equal(2, created.Count);
        created[1].Send(IndexChangeKind.Create);
        Assert.Equal(2, notices.Count);
    }

    [Fact]
    public void StartupHintsAreDeliveredAfterSuccessfulCreation()
    {
        using var registrations = new MonitorRegistrations();
        var notices = new List<MonitorHint>();
        registrations.Connect("Q:", notices.Add, publish =>
        {
            var resource = new Registration(publish);
            resource.Send(IndexChangeKind.Create);
            Assert.Empty(notices);
            return resource;
        });
        Assert.Equal(IndexChangeKind.Create, Assert.Single(notices).Kind);
    }

    [Fact]
    public void StartupOverflowRequestsReconciliation()
    {
        using var registrations = new MonitorRegistrations();
        var notices = new List<MonitorHint>();
        registrations.Connect("Q:", notices.Add, publish =>
        {
            var resource = new Registration(publish);
            for (int i = 0; i < 257; i++) resource.Send(IndexChangeKind.Create);
            return resource;
        });
        Assert.Equal(IndexChangeKind.Offline, Assert.Single(notices).Kind);
    }

    [Fact]
    public void RemovedRegistrationCannotNotify()
    {
        using var registrations = new MonitorRegistrations();
        var notices = new List<MonitorHint>();
        Registration? resource = null;
        registrations.Connect("Q:", notices.Add, publish => resource = new(publish));
        registrations.Retain(_ => false);
        Assert.True(resource!.Disposed);
        resource.Send(IndexChangeKind.Offline);
        Assert.Empty(notices);
    }

    [Fact]
    public void FailedCreationCannotNotifyAndCanBeRetried()
    {
        using var registrations = new MonitorRegistrations();
        var notices = new List<MonitorHint>();
        Registration? abandoned = null;
        Assert.Throws<IOException>(() => registrations.Connect("Q:", notices.Add, publish =>
        {
            abandoned = new(publish);
            abandoned.Send(IndexChangeKind.Offline);
            throw new IOException();
        }));
        abandoned!.Send(IndexChangeKind.Offline);
        Assert.Empty(notices);
        registrations.Connect("Q:", notices.Add, publish => new Registration(publish));
    }
}
