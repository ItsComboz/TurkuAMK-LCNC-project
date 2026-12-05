using HorsingAround.Networking;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

static class Program
{
    private static int assertions;
    static void Check(bool success, string message) { assertions++; if (!success) throw new Exception(message); }
    static NetworkEntityState Enemy(uint id, NetworkPeer owner = NetworkPeer.Player1) => new NetworkEntityState {
        Target = new NetworkTarget(NetworkTargetKind.Enemy, id), Owner = owner, Health = 100, MaxHealth = 100,
        Pose = new NetworkPose { X = 1, Y = 2, Sequence = 1 } };
    static NetworkReplicaStore Store() { var result = new NetworkReplicaStore(); result.Begin("test-session", 1, NetworkPeer.Player1); return result; }
    static void Main()
    {
        Routing(); EpochsAndReplay(); AuthorityAndMigration(); Convergence(); ReviveConvergence(); Lobby(); MotionContent(); MotionPacket();
        Console.WriteLine("COOP_CORE_PASS: " + assertions + " assertions; 400 seeded loss/reordering/duplication scenarios; targeted routing, epochs, replay fencing, owner versions, reliable convergence, terminal enemy death, versioned player revival, tombstones and lobby readiness.");
    }
    static void MotionPacket()
    {
        var json = new JsonSerializerOptions { IncludeFields = true, IgnoreReadOnlyProperties = true };
        var state = Enemy(17); state.Pose.Sequence = 9007199254740993UL;
        state.Pose.SampleTime = 125.125; state.Pose.Alpha = .47f; state.Pose.Blur = .21f;
        state.Pose.RootScaleX = 1.15f; state.Pose.VelocityX = 3.2f;
        var packet = new NetworkStatePacket { Session = "test-session", Stage = 1, Sender = NetworkPeer.Player1,
            Sequence = 9007199254740995UL, Entities = new[] { state } };
        byte[] wire = JsonSerializer.SerializeToUtf8Bytes(packet, json);
        var received = JsonSerializer.Deserialize<NetworkStatePacket>(wire, json);
        Check(received.Sequence == packet.Sequence && received.Entities[0].Pose.Sequence == state.Pose.Sequence,
            "Single-pass state packet preserves 64-bit sequence precision");
        Check(received.Entities[0].Pose.SameContent(state.Pose) && received.Entities[0].Pose.SampleTime == state.Pose.SampleTime,
            "Single-pass state packet preserves full visual pose and clock");
        var old = new NetworkMessage { Session = packet.Session, Stage = packet.Stage, Sender = packet.Sender,
            Sequence = packet.Sequence, Event = NetworkEventKind.EnemyState, Target = new NetworkTarget(NetworkTargetKind.World),
            Payload = JsonSerializer.Serialize(new NetworkStateBatch { Entities = packet.Entities }, json) };
        Check(wire.Length < JsonSerializer.SerializeToUtf8Bytes(old, json).Length, "Motion packet removes nested JSON overhead");
        var store = Store(); var original = Enemy(17); Check(store.Spawn(NetworkPeer.Player1, original), "Motion fixture spawns");
        state.Revision = 100; state.Health = 1; state.Pose.X = 7;
        Check(store.Apply(NetworkPeer.Player1, state, true), "Fresh motion applies");
        Check(store.Entities[state.Target].Health == 100 && store.Entities[state.Target].Pose.X == 7,
            "Unordered packet cannot author durable damage");
        Check(!store.Apply(NetworkPeer.Player1, original, true), "Reordered old motion cannot rewind");
        Check(!store.Apply(NetworkPeer.Player2, state, true), "Wrong owner motion rejected");
        state.LifeVersion++; state.Pose.Sequence++;
        Check(!store.Apply(NetworkPeer.Player1, state, true), "Motion cannot advance a life phase before reliable confirmation");
    }
    static void ReviveConvergence()
    {
        for(int seed=0;seed<200;seed++)
        {
            var random=new Random(seed);var store=Store();
            var initial=new NetworkEntityState{Target=new NetworkTarget(NetworkTargetKind.Player,2),Owner=NetworkPeer.Player2,Health=100,MaxHealth=100};
            Check(store.Spawn(NetworkPeer.Player1,initial),"Player spawn for revive scenario");
            var down=initial.Copy();down.Alive=false;down.Downed=true;down.Health=0;down.LifeVersion=2;down.Revision=2;down.Pose.Sequence=2;
            var rising=down.Copy();rising.Alive=true;rising.Downed=false;rising.Recovering=true;rising.Health=40;rising.LifeVersion=3;rising.Revision=3;rising.Pose.Sequence=3;
            var standing=rising.Copy();standing.Recovering=false;standing.LifeVersion=4;standing.Revision=4;standing.Pose.Sequence=4;
            var packets=new[]{down,rising,standing,down.Copy(),rising.Copy()}.OrderBy(_=>random.Next()).ToArray();
            foreach(var packet in packets)store.Apply(NetworkPeer.Player2,packet,random.Next(2)==0);
            store.Apply(NetworkPeer.Player2,standing,false); // The next reliable keyframe repairs loss.
            down.Pose.Sequence=1000;Check(!store.Apply(NetworkPeer.Player2,down,true),"Old-life motion rejected after resurrection");
            var state=store.Entities[initial.Target];
            Check(state.Alive&&!state.Downed&&!state.Recovering&&state.Health==40&&state.LifeVersion==4,"Revive converges after duplication, loss and reordering");
            Check(state.Pose.Sequence==4,"Old-life pose cannot contaminate the revived player");
            var future=standing.Copy();future.LifeVersion=5;future.Pose.Sequence=5;
            Check(!store.Apply(NetworkPeer.Player2,future,true),"Unreliable motion cannot authorize a new life phase");
        }
    }
    static void MotionContent()
    {
        var original = new NetworkPose();
        Check(original.SameContent(original.Copy()), "A stationary pose can sleep");
        Check(!original.SameContent(null), "Missing pose always sends");
        foreach (var field in typeof(NetworkPose).GetFields())
        {
            var changed = original.Copy();
            if (field.FieldType == typeof(float)) field.SetValue(changed, (float)field.GetValue(changed) + .25f);
            else if (field.FieldType == typeof(double)) field.SetValue(changed, (double)field.GetValue(changed) + .25);
            else if (field.FieldType == typeof(int)) field.SetValue(changed, (int)field.GetValue(changed) + 1);
            else if (field.FieldType == typeof(bool)) field.SetValue(changed, !(bool)field.GetValue(changed));
            else if (field.FieldType == typeof(ulong)) field.SetValue(changed, (ulong)1);
            else throw new Exception("Add replication coverage for " + field.Name);
            bool clockOnly = field.Name == nameof(NetworkPose.Sequence) || field.Name == nameof(NetworkPose.SampleTime);
            Check(original.SameContent(changed) == clockOnly, "Delta replication covers " + field.Name);
        }
        foreach (double invalid in new[] { double.NaN, double.PositiveInfinity, double.NegativeInfinity, -1d })
            Check(!new NetworkPose { SampleTime = invalid }.IsFinite, "Invalid remote timestamp is rejected");
    }
    static void Lobby()
    {
        var lobby = new CoopLobbyState();
        Check(!lobby.BothPresent && !lobby.BothReady, "Empty lobby cannot start");
        lobby.Apply(NetworkPeer.Player1, new NetworkLobbyPresence { InLobby=true, Revision=1 });
        Check(!lobby.BothPresent, "Ready stays blocked while peer is still in the stage");
        lobby.Apply(NetworkPeer.Player2, new NetworkLobbyPresence { InLobby=true, Revision=1 });
        lobby.Apply(NetworkPeer.Player1, new NetworkLobbyPresence { InLobby=true, Ready=true, Revision=2 });
        Check(lobby.IsReady(NetworkPeer.Player1) && !lobby.BothReady,"One ready does not start");
        lobby.Apply(NetworkPeer.Player2, new NetworkLobbyPresence { InLobby=true, Ready=true, Revision=2 });
        Check(lobby.BothReady,"Both ready starts the shared run");
        lobby.EnterStage(); Check(!lobby.BothPresent && !lobby.BothReady,"Entering a stage consumes both ready states");
        Check(!lobby.Apply(NetworkPeer.Player2,new NetworkLobbyPresence { InLobby=true,Ready=true,Revision=2 }),"Old ready replay cannot reopen the lobby");
        lobby.Apply(NetworkPeer.Player1, new NetworkLobbyPresence { InLobby=true, Revision=3 });
        Check(!lobby.BothPresent && !lobby.IsReady(NetworkPeer.Player1),"Quit returns only the quitting player");
        lobby.Apply(NetworkPeer.Player2, new NetworkLobbyPresence { InLobby=true, Revision=3 });
        Check(lobby.BothPresent && !lobby.BothReady,"Both must ready up again after returning");
    }
    static void Routing()
    {
        var router = new NetworkEventRouter(); var a = new NetworkTarget(NetworkTargetKind.Player,1); var b = new NetworkTarget(NetworkTargetKind.Enemy,1);
        int hits = 0; var subscription = router.Subscribe(a, m => hits++);
        router.Dispatch(new NetworkMessage { Target = b }); Check(hits == 0,"Same ID in different target kinds must not collide");
        router.Dispatch(new NetworkMessage { Target = a }); Check(hits == 1,"Exact event target receives event");
        subscription.Dispose(); subscription.Dispose(); router.Dispatch(new NetworkMessage { Target = a }); Check(hits == 1,"Disposed target never receives a later scene event");
        var old = router.Subscribe(a, m => hits += 10); router.Clear();
        using var fresh = router.Subscribe(a, m => hits++); old.Dispose(); router.Dispatch(new NetworkMessage { Target = a });
        Check(hits == 2,"Disposing an old-stage subscription cannot remove a new-stage listener");
    }
    static void EpochsAndReplay()
    {
        var store = Store(); var m = new NetworkMessage { Session="test-session", Stage=1, Sender=NetworkPeer.Player1, Sequence=1, Event=NetworkEventKind.EnemySpawn };
        Check(store.AcceptEnvelope(m,true),"First reliable event"); Check(!store.AcceptEnvelope(m,true),"Duplicate reliable event");
        for(ulong i=2;i<10000;i++){m.Sequence=i;Check(store.AcceptEnvelope(m,true),"Monotonic reliable stream");}
        m.Sequence=1;Check(!store.AcceptEnvelope(m,true),"Ancient attack replay after 8192 events remains fenced");
        m.Sequence=10001;m.Stage=0;Check(!store.AcceptEnvelope(m,true),"Previous stage rejected");
        m.Stage=1;m.Session="old";Check(!store.AcceptEnvelope(m,true),"Previous session rejected");m.Session="test-session";m.Sender=NetworkPeer.Player2;Check(!store.AcceptEnvelope(m,true),"Forged sender rejected");
    }
    static void AuthorityAndMigration()
    {
        var store=Store();var enemy=Enemy(5);Check(!store.Spawn(NetworkPeer.Player2,enemy),"Guest cannot spawn enemies");Check(store.Spawn(NetworkPeer.Player1,enemy),"Host spawn");
        var changed=enemy.Copy();changed.Pose.X=90;changed.Pose.Sequence=2;changed.Health=1;changed.Revision=2;
        Check(!store.Apply(NetworkPeer.Player2,changed,false),"Non-owner damage/position rejected");
        Check(store.Apply(NetworkPeer.Player1,changed,true),"Owner motion accepted");Check(store.Entities[enemy.Target].Health==100,"Unreliable motion never commits health");
        Check(store.Apply(NetworkPeer.Player1,changed,false),"Durable health is independent of pose watermark");Check(store.Entities[enemy.Target].Health==1,"Reliable health commit");
        var transfer=changed.Copy();transfer.Owner=NetworkPeer.Player2;transfer.OwnershipVersion=2;transfer.SimulationState="complete-ai-state";transfer.Pose.Sequence=0;
        Check(!store.Transfer(NetworkPeer.Player2,transfer),"Only host grants ownership");Check(store.Transfer(NetworkPeer.Player1,transfer),"Host transfer carries complete AI state");
        changed.Pose.Sequence=999;changed.Revision=999;Check(!store.Apply(NetworkPeer.Player1,changed,false),"Old owner is fenced after transfer");
        var next=transfer.Copy();next.Pose.Sequence=1;next.Revision++;Check(store.Apply(NetworkPeer.Player2,next,false),"New owner starts its own motion sequence");
        var boss=Enemy(6);boss.Boss=true;store.Spawn(NetworkPeer.Player1,boss);boss.Owner=NetworkPeer.Player2;boss.OwnershipVersion++;boss.SimulationState="state";Check(!store.Transfer(NetworkPeer.Player1,boss),"Boss never migrates");
        var dead=next.Copy();dead.Revision++;dead.Alive=false;dead.Health=0;store.Apply(NetworkPeer.Player2,dead,false);
        next.Revision=9999;next.Alive=true;next.Health=100;store.Apply(NetworkPeer.Player2,next,false);Check(!store.Entities[enemy.Target].Alive&&store.Entities[enemy.Target].Health==0,"Late live snapshot cannot resurrect a corpse");
        store.Remove(enemy.Target,ulong.MaxValue);Check(!store.Spawn(NetworkPeer.Player1,enemy),"Despawn tombstone blocks delayed spawn");
        changed.Pose.X=float.NaN;Check(!store.Apply(NetworkPeer.Player1,changed,true),"NaN cannot enter the simulation");
    }
    static void Convergence()
    {
        var json=new JsonSerializerOptions{IncludeFields=true};
        for(int seed=0;seed<200;seed++)
        {
            var random=new Random(seed);var replica=Store();var latest=new List<NetworkEntityState>();var delayed=new List<NetworkEntityState>();
            for(uint id=1;id<=40;id++){var state=Enemy(id);replica.Spawn(NetworkPeer.Player1,state);latest.Add(state);}
            for(int tick=1;tick<=200;tick++)
            {
                foreach(var state in latest)
                {
                    state.Pose.Sequence++;state.Pose.X+=(float)random.NextDouble();state.Pose.Y-=(float)random.NextDouble();
                    if(tick%17==0){state.Health=Math.Max(0,state.Health-9);state.Revision++;state.Alive=state.Health>0;}
                    if(random.NextDouble()>.35)delayed.Add(state.Copy());
                    if(random.NextDouble()<.15)delayed.Add(state.Copy());
                }
                // State is allowed to be arbitrarily late and out of order.
                for(int n=0;n<30&&delayed.Count>0;n++){int index=random.Next(delayed.Count);var packet=delayed[index];delayed.RemoveAt(index);replica.Apply(NetworkPeer.Player1,packet,true);}
                if(tick%40==0)foreach(var state in latest)replica.Apply(NetworkPeer.Player1,state,false);
            }
            foreach(var state in latest)replica.Apply(NetworkPeer.Player1,state,false);
            foreach(var stale in delayed.OrderByDescending(s=>s.Pose.Sequence))replica.Apply(NetworkPeer.Player1,stale,true);
            foreach(var state in latest)
            {
                var canonical=replica.Entities[state.Target];Check(canonical.Pose.Sequence==state.Pose.Sequence&&canonical.Pose.X==state.Pose.X&&canonical.Health==state.Health&&canonical.Alive==state.Alive,"Reliable final keyframe converges after arbitrary state loss/reordering/duplication, seed="+seed);
                var roundtrip=JsonSerializer.Deserialize<NetworkEntityState>(JsonSerializer.Serialize(state,json),json);Check(roundtrip.Pose.Sequence==state.Pose.Sequence,"Wire DTO preserves sequence precision");
            }
        }
    }
}
