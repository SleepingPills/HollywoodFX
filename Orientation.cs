using System;
using System.Runtime.CompilerServices;
using EFT.CameraControl;
using HollywoodFX.Helpers;
using UnityEngine;

namespace HollywoodFX;

[Flags]
public enum CamDir
{
    None = 0,
    Front = 1 << 0,
    Angled = 1 << 1,
    Left = 1 << 6,
    Right = 1 << 7,
    All = ~0
}

[Flags]
public enum WorldDir
{
    None = 0,
    Horizontal = 1 << 1,
    Vertical = 1 << 2,
    Up = 1 << 3,
    Down = 1 << 4,
    All = ~0
}

public static class OrientationEnumExtensions
{
    public static bool IsSet(this CamDir self, CamDir flag)
    {
        return (self & flag) == flag;
    }

    public static bool IsSet(this WorldDir self, WorldDir flag)
    {
        return (self & flag) == flag;
    }
}

public static class Orientation
{
    private const float FrontAngle = 107.5f;

    private const float AngledAngle = 170.0f;

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 GetNormOffset(Vector3 normal, CamDir camDir, float camAngle)
    {
        return GetNormOffset(normal, camDir, camAngle, CameraManager.Instance.Camera.transform.forward);
    }

    // The direction and the angle are the ones GetCamDir returned for this normal
    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static Vector3 GetNormOffset(Vector3 normal, CamDir camDir, float camAngle, Vector3 cameraForward)
    {
        if (!camDir.IsSet(CamDir.Front) || !camDir.IsSet(CamDir.Angled)) return normal;

        var adjustment = camAngle - FrontAngle;

        return adjustment <= 1e-3f ? normal : VectorMath.IncreaseAngleBetweenVectors(-cameraForward, normal, adjustment);
    }


    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTuple<CamDir, float> GetCamDir(Vector3 normal)
    {
        return GetCamDir(normal, CameraManager.Instance.Camera.transform.forward);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static ValueTuple<CamDir, float> GetCamDir(Vector3 normal, Vector3 cameraForward)
    {
        var camAngle = Vector3.Angle(cameraForward, normal);
        var camAngleSigned = Vector3.SignedAngle(cameraForward, normal, Vector3.up);

        var camDir = CamDir.None;
        if (camAngle > FrontAngle)
        {
            camDir |= CamDir.Front;
        }

        if (camAngle < AngledAngle)
        {
            camDir |= CamDir.Angled;
        }

        switch (camAngleSigned)
        {
            case > 0:
                camDir |= CamDir.Right;
                break;
            case < 0:
                camDir |= CamDir.Left;
                break;
        }

        return new ValueTuple<CamDir, float>(camDir, camAngle);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public static WorldDir GetWorldDir(Vector3 normal)
    {
        var worldAngle = Vector3.Angle(Vector3.down, normal);

        var worldDir = WorldDir.None;
        if (worldAngle > 45 & worldAngle < 135)
        {
            worldDir |= WorldDir.Horizontal;
        }
        else
        {
            worldDir |= WorldDir.Vertical;

            if (worldAngle >= 135)
            {
                worldDir |= WorldDir.Up;
            }
            else
            {
                worldDir |= WorldDir.Down;
            }
        }

        return worldDir;
    }
}