namespace Contracts.Core.Industries
{
    public enum Recovery { Keep, Pickup, Redispatch, Replan }

    public enum Leg { Other, EmptyHaul, Transport, StockLoad, StockUnload }
    public enum Arrival { Replan, Idle, SpotLoad, SpotUnload, BeginWork, SendLoad, ReleaseEmpty, SetOut }

    public static class ServiceDecisions
    {
        public static Arrival Completed(CarStage stage, Leg leg, bool cargoPlanned)
        {
            switch (leg)
            {
                case Leg.EmptyHaul when stage == CarStage.ToShipper:
                    return cargoPlanned ? Arrival.SpotLoad : Arrival.Idle;
                case Leg.Transport when stage == CarStage.ToReceiver:
                    return Arrival.SpotUnload;
                case Leg.EmptyHaul when stage == CarStage.Loading:
                case Leg.Transport when stage == CarStage.Unloading:
                    return Arrival.BeginWork;
                case Leg.StockLoad: return Arrival.SendLoad;
                case Leg.StockUnload: return Arrival.ReleaseEmpty;
                case Leg.Transport when stage == CarStage.ToInterchange:
                case Leg.EmptyHaul when stage == CarStage.ToInterchange:
                    return Arrival.SetOut;
                default: return Arrival.Replan;
            }
        }

        // A bridge load starts on an interchange too. Losing its job does not finish its trip.
        public static Recovery Recover(CarStage stage, string atInterchange, string destination,
            bool hasJob, bool activeBridge, bool waitingAtIndustry)
        {
            if (hasJob) return Recovery.Keep;
            if (atInterchange != null && (stage == CarStage.OffMap ||
                stage == CarStage.ToInterchange && atInterchange == destination))
                return Recovery.Pickup;
            if (activeBridge && stage == CarStage.ToInterchange)
                return Recovery.Redispatch;
            return stage == CarStage.Idle || waitingAtIndustry ? Recovery.Keep : Recovery.Replan;
        }
    }

    /// <summary>A transient date during load must not trigger any part of the service.</summary>
    public sealed class DayGate
    {
        private int last, count;

        public bool Settled(int current, int read)
        {
            if (current < 0 || read == current || read == current + 1)
            {
                count = 0;
                return true;
            }
            count = read == last ? count + 1 : 1;
            last = read;
            return count >= 5;
        }
    }
}
