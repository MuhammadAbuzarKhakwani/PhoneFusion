using PhoneFusion.Transfer.Scheduling;

namespace PhoneFusion.Tests;

/// <summary>
/// The file-transfer scheduler (written, not yet connected to the app), checked against the results worked out in the course's
/// own scheduling labs (Lab 5: FCFS, SJF, Priority, SRTF; Lab 6: Round Robin, LJF, LRTF), on the same two
/// process tables. If these pass, the product's scheduler and the lab programs agree.
/// </summary>
public class LabWorkloadTests
{
    private static (double Wt, double Tat, double Rt) Averages(RunSummary run) =>
        (Math.Round(run.MeanWaiting, 2), Math.Round(run.MeanTurnaround, 2), Math.Round(run.MeanResponse, 2));

    private static string Order(RunSummary run) => string.Join(' ', run.Gantt.Select(b => b.Job.Name));

    [Fact]
    public void Fcfs_on_workload_A_matches_lab_5()
    {
        var run = ReplaySimulator.RunTimeUnits(Workloads.LabA, new FirstComeFirstServed());
        Assert.Equal((11.40, 17.00, 11.40), Averages(run));
        Assert.Equal([0, 7, 10, 18, 22], run.Jobs.Select(j => Math.Round(j.Waiting, 6)));
        Assert.Equal([0, 8, 12, 21, 26], run.Gantt.Select(b => b.Start));
        Assert.Equal(28, run.Makespan, 6);
        Assert.Equal(1.0, run.Utilization, 6);
        Assert.Equal(0.18, Math.Round(run.Throughput, 2));
    }

    [Fact]
    public void Sjf_on_workload_A_matches_lab_5()
    {
        var run = ReplaySimulator.RunTimeUnits(Workloads.LabA, new ShortestJobFirst());
        Assert.Equal((8.20, 13.80, 8.20), Averages(run));
        Assert.Equal("P1 P5 P2 P4 P3", Order(run));
        Assert.Equal(4, run.ContextSwitches);
    }

    [Fact]
    public void Priority_on_workload_A_matches_lab_5()
    {
        var run = ReplaySimulator.RunTimeUnits(Workloads.LabA, new PriorityWithAgeing(double.PositiveInfinity, preemptive: false));
        Assert.Equal((10.60, 16.20, 10.60), Averages(run));
    }

    [Fact]
    public void Srtf_on_workload_A_matches_the_lab_5_program_output()
    {
        // The lab's program printed 6.6 / 12.2 / 4.4 with this chart; its typed table (5.20 / 10.80 / 2.80) does not match the chart.
        var run = ReplaySimulator.RunTimeUnits(Workloads.LabA, new ShortestRemainingTimeFirst());
        Assert.Equal((6.60, 12.20, 4.40), Averages(run));
        Assert.Equal("P1 P2 P5 P4 P1 P3", Order(run));
        Assert.Equal([0, 1, 5, 7, 12, 19], run.Gantt.Select(b => b.Start));
        Assert.Equal(5, run.ContextSwitches);
    }

    [Fact]
    public void Workload_B_has_idle_time_and_matches_lab_5()
    {
        var fcfs = ReplaySimulator.RunTimeUnits(Workloads.LabB, new FirstComeFirstServed());
        Assert.Equal((4.80, 7.80, 4.80), Averages(fcfs));
        Assert.Equal(68.18, Math.Round(fcfs.Utilization * 100, 2));
        Assert.Equal(0.23, Math.Round(fcfs.Throughput, 2));

        Assert.Equal((2.20, 5.20, 2.20), Averages(ReplaySimulator.RunTimeUnits(Workloads.LabB, new ShortestJobFirst())));
        Assert.Equal((3.60, 6.60, 3.60), Averages(ReplaySimulator.RunTimeUnits(Workloads.LabB, new PriorityWithAgeing(double.PositiveInfinity, preemptive: false))));
    }

    [Fact]
    public void Round_robin_with_quantum_3_matches_lab_6()
    {
        var run = ReplaySimulator.RunTimeUnits(Workloads.LabA, new RoundRobin(3));
        Assert.Equal("P1 P2 P3 P4 P1 P5 P2 P3 P4 P1 P3", Order(run));
        Assert.Equal([0, 3, 6, 9, 12, 15, 17, 18, 21, 23, 25], run.Gantt.Select(b => b.Start));
        Assert.Equal((14.60, 20.20, 4.60), Averages(run));
        Assert.Equal(10, run.ContextSwitches);

        var b = ReplaySimulator.RunTimeUnits(Workloads.LabB, new RoundRobin(3));
        Assert.Equal((4.40, 7.40, 3.00), Averages(b));
        Assert.Equal(4, b.ContextSwitches);
    }

    [Theory]
    [InlineData(1, 1.20, 25)]
    [InlineData(2, 2.80, 13)]
    [InlineData(3, 4.60, 10)]
    [InlineData(4, 6.00, 8)]
    [InlineData(10, 11.40, 4)]
    public void The_quantum_sweep_matches_lab_6(int quantum, double averageResponse, int contextSwitches)
    {
        var run = ReplaySimulator.RunTimeUnits(Workloads.LabA, new RoundRobin(quantum));
        Assert.Equal(averageResponse, Math.Round(run.MeanResponse, 2));
        Assert.Equal(contextSwitches, run.ContextSwitches);
    }

    [Fact]
    public void A_large_quantum_turns_round_robin_into_fcfs()
    {
        Assert.Equal(11.40, Math.Round(ReplaySimulator.RunTimeUnits(Workloads.LabA, new RoundRobin(9)).MeanWaiting, 2));
    }

    [Fact]
    public void Ljf_matches_lab_6()
    {
        var run = ReplaySimulator.RunTimeUnits(Workloads.LabA, new LongestJobFirst());
        Assert.Equal("P1 P3 P4 P2 P5", Order(run));
        Assert.Equal((12.60, 18.20, 12.60), Averages(run));
        Assert.Equal(4, run.ContextSwitches);
        Assert.Equal((4.80, 7.80, 4.80), Averages(ReplaySimulator.RunTimeUnits(Workloads.LabB, new LongestJobFirst())));
    }

    [Fact]
    public void Lrtf_matches_lab_6()
    {
        var run = ReplaySimulator.RunTimeUnits(Workloads.LabA, new LongestRemainingTimeFirst());
        Assert.Equal((18.40, 24.00, 7.00), Averages(run));
        Assert.Equal(18, run.ContextSwitches);
    }
}
