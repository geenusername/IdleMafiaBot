using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace IdleMafiaBot
{

    sealed class Turns
    {
        readonly object gate = new object();
        readonly List<Bot> order;
        int next;
        Bot holder;

        public Turns(IEnumerable<Bot> bots) { order = bots.ToList(); }

        public void Take(Bot b, Func<bool> stopped)
        {
            lock (gate)
                while (true)
                {
                    if (stopped()) throw new StopException();
                    int i = order.IndexOf(b);
                    if (i < 0) return;
                    if (holder == null && order[next] == b) { holder = b; return; }
                    Monitor.Wait(gate, 500);
                }
        }

        public void Pass(Bot b)
        {
            lock (gate)
            {
                if (holder == b) holder = null;
                int i = order.IndexOf(b);
                if (i >= 0) next = (i + 1) % order.Count;
                Monitor.PulseAll(gate);
            }
        }

        public void Leave(Bot b)
        {
            lock (gate)
            {
                int i = order.IndexOf(b);
                if (i < 0) return;
                if (holder == b) holder = null;
                order.RemoveAt(i);
                if (order.Count == 0) next = 0;
                else { if (next > i) next--; next %= order.Count; }
                Monitor.PulseAll(gate);
            }
        }
    }
}
