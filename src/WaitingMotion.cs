using System;
using System.Windows;
using VPet_Simulator.Core;
using static VPet_Simulator.Core.GraphInfo;

namespace VPetCompanion;

internal sealed class WaitingMotion
{
    private static readonly string[] Gestures = { "bubbles", "meowlook", "tennis", "yawning", "meow" };
    private DateTime next, until, lastStep;
    private Vector remaining;
    private string graph = "default";
    private bool walkNext;

    public void Reset()
    {
        next = default;
        remaining = default;
        graph = "default";
    }

    public string Update(Main pet, DateTime now, bool allowMove)
    {
        if (next == default)
        {
            walkNext = true;
            next = now.AddSeconds(Random.Shared.Next(3, 6));
        }
        if (now >= next)
        {
            bool walking = walkNext && allowMove && BeginWalk(pet);
            if (!walking) graph = Gestures[Random.Shared.Next(Gestures.Length)];
            walkNext = !walking;
            until = now.AddSeconds(walking ? 9 : Random.Shared.Next(3, 6));
            next = until.AddSeconds(Random.Shared.Next(3, 8));
            lastStep = now;
        }
        if (now >= until || (!allowMove && remaining.Length > 0))
        {
            graph = "default";
            remaining = default;
        }
        if (remaining.Length > 0)
        {
            var controller = pet.Core.Controller;
            double zoom = Math.Max(0.1, controller.ZoomRatio);
            double distance = Math.Min(remaining.Length, Math.Clamp((now - lastStep).TotalSeconds, 0, .25) * 66 * zoom);
            var step = remaining / remaining.Length * distance;
            step.X = Bound(step.X, controller.GetWindowsDistanceLeft(), controller.GetWindowsDistanceRight(), 6, 6);
            step.Y = Bound(step.Y, controller.GetWindowsDistanceUp(), controller.GetWindowsDistanceDown(), 46, 44);
            if (step.Length > 0) controller.MoveWindows(step.X / zoom, step.Y / zoom);
            remaining -= step;
            if (remaining.Length < 1 || (distance > 0 && step.Length < .1))
            {
                remaining = default;
                graph = "default";
            }
        }
        lastStep = now;
        return graph;
    }

    private bool BeginWalk(Main pet)
    {
        var controller = pet.Core.Controller;
        var random = Random.Shared;
        double zoom = Math.Max(.1, controller.ZoomRatio);
        double desired = random.Next(130, 340) * zoom * (random.Next(2) == 0 ? -1 : 1);
        double left = controller.GetWindowsDistanceLeft(), right = controller.GetWindowsDistanceRight();
        double x = Bound(desired, left, right, 6, 6);
        if (Math.Abs(x) < 36) x = Bound(-desired, left, right, 6, 6);
        if (Math.Abs(x) < 8) return false;
        string walk = x < 0 ? "walk.left" : "walk.right";
        if (pet.Core.Graph.FindGraph(walk, AnimatType.B_Loop, IGameSave.ModeType.Nomal) == null) return false;
        double y = Bound(random.Next(-110, 111) * zoom, controller.GetWindowsDistanceUp(),
            controller.GetWindowsDistanceDown(), 46, 44);
        remaining = new Vector(x, y);
        graph = walk;
        return true;
    }

    private static double Bound(double delta, double before, double after, double marginBefore, double marginAfter) =>
        Math.Clamp(delta, -Math.Max(0, before - marginBefore), Math.Max(0, after - marginAfter));
}
