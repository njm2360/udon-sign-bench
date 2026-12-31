using UdonSharp;
using UnityEngine;

[UdonBehaviourSyncMode(BehaviourSyncMode.None)]
public class SignBenchButton : UdonSharpBehaviour
{
    [SerializeField] private SignBench bench = null;
    [SerializeField] private int pattern = 1;

    public override void Interact()
    {
        bench.StartPattern(pattern);
    }
}
