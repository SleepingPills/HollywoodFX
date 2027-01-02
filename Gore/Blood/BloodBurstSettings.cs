using System;
using UnityEngine;

namespace HollywoodFX.Gore.Blood;

/*
 * The data format of the blood templates. The names and defaults of the fields are those of the prototype in the Unity project, which is
 * where the templates are edited and written to JSON. Only the system config at the end is not part of the JSON.
 */

/// <summary>A value that is picked anew, somewhere between min and max, usually every time a burst is emitted.</summary>
public struct FloatRange(float min, float max)
{
    public float min = min;
    public float max = max;

    public readonly float Pick(System.Random random)
    {
        return min + (max - min) * (float)random.NextDouble();
    }
}

/// <summary>Like FloatRange, for whole numbers. Both ends can be picked.</summary>
public struct IntRange(int min, int max)
{
    public int min = min;
    public int max = max;

    public readonly int Pick(System.Random random)
    {
        var low = Math.Min(min, max);
        var high = Math.Max(min, max);
        return (int)(low + (long)(random.NextDouble() * ((long)high - low + 1)));
    }
}

/// <summary>The emission of one sheet, for a sheet that does not use that of the burst.</summary>
public class BloodEmissionSettings
{
    // What every sheet had before the tail volume was a setting. Templates saved before that get this.
    public const float DefaultTailVolume = 3.6666667f;

    // How long the wound keeps feeding this sheet. It stays attached to the emitter for this long.
    public float emitDuration = 0.35f;
    // How many times this sheet is emitted, picked per burst. It repeats on its own, whatever the sheets that follow the burst do.
    public IntRange pulses = new(1, 1);
    // Seconds from the start of one emission to the start of the next. At 0 nothing is repeated.
    public float pulseInterval = 0.6f;
    // Seconds a particle stays in the air, picked per particle. Whatever hits a surface is gone at once.
    public FloatRange particleLifetime = new(1.5f, 3.5f);
    // Speed of the last blood out, relative to the first
    public float tailSpeed = 0.25f;
    // Fluid in the last blood out, relative to the first
    public float tailVolume = DefaultTailVolume;
    public float speedNoise = 0.5f;
    public float directionNoise = 0.3f;
    public float emitRadius = 0.012f;
    public float inheritVelocity = 1f;
}

/// <summary>The dynamics of one sheet, for a sheet that does not use those of the burst.</summary>
public class BloodDynamicsSettings
{
    public float viscosity = 12f;
    public float tension = 30f;
    public float drag = 0.2f;
    // Torn fluid flies like drops of this size instead of like thin film
    public float dropDragMm = 2f;
    public float gravity = 9.81f;
    public float turbulence = 1.2f;
}

/// <summary>The tearing of one sheet, for a sheet that does not use those of the burst.</summary>
public class BloodTearingSettings
{
    // Film thinner than this tears open
    public float tearThicknessMm = 0.04f;
    // How fast the tear thickness grows with the time in the air
    public float tearGrowth = 2.5f;
    public float rimWidth = 1.5f;
    public float tearNoise = 0.8f;
    public float tearNoiseAcross = 9f;
    public float tearNoiseAlong = 4f;
    // Share of the emission, counted from its end, over which the sheet breaks up into spray, however thick it is
    public float tailSpray;
}

/// <summary>The volume of one sheet, for a sheet that does not use those of the burst.</summary>
public class BloodVolumeSettings
{
    public const float DefaultEdgeThickness = 2.5f;

    // Visual thickness of the film relative to its physical thickness
    public float thicknessExaggeration = 14f;
    public float minThickness = 0.002f;
    public float maxThickness = 0.03f;
    // Extra thickness of the rounded bead along torn edges
    public float rimBead = 0.004f;
    // Seen edge-on, the film is drawn this many times thicker. 1 is off.
    public float edgeThickness = DefaultEdgeThickness;
    public float ripple = 0.5f;
    public float rimRounding = 1f;
}

/// <summary>The strands of one sheet, for a sheet that does not use those of the burst.</summary>
public class BloodStrandSettings
{
    public float strandVolume = 10f;
    public float strandDensity = 0.2f;
    public float maxStrandRadius = 0.006f;
    public float minStrandRadius = 0.0005f;
    public float beadLength = 0.02f;
    public float beadFrequency = 0.35f;
}

/// <summary>The drops of one sheet, for a sheet that does not use those of the burst.</summary>
public class BloodDropSettings
{
    // Share of torn cells that turn into a drop. Fewer drops are bigger ones.
    public float dropletDensity = 0.18f;
    // Every drop gets its own size between these, relative to the fluid it carries. Small ones are more common.
    public FloatRange dropletSize = new(0.45f, 2.4f);
    // Drops are stretched along their path by this many seconds of travel
    public float dropletStretch = 0.0012f;
    public float dropletMaxStretch = 1.5f;
}

/// <summary>
/// One sheet of a burst. A sheet is a slice of the surface of a cone that has its tip in the wound and opens along
/// the direction the blood leaves.
/// </summary>
public class BloodSheetSettings
{
    public const int MaxProbesAcross = 10;
    public const int MaxProbesAlong = 12;

    // What every sheet had before the number of tongues was a setting. Templates saved before that get this.
    public const float DefaultTongues = 2.33f;

    // How likely this sheet is part of a burst. 1: always.
    public float chance = 1f;
    // Speed of the first blood out, in m/s
    public FloatRange speed = new(4.5f, 5.5f);
    // How wide the cone opens, in degrees from the wound direction
    public FloatRange coneDeg = new(18f, 28f);
    // How far around the cone the sheet reaches, in degrees
    public FloatRange arcDeg = new(160f, 220f);
    // How far the sheet turns around the wound direction while it is emitted, in degrees
    public FloatRange twistDeg = new(40f, 90f);
    // How far the whole sheet leans away from the wound direction, in degrees. The side it leans to is random.
    public FloatRange tiltDeg = new(0f, 6f);
    // Amount of blood in the sheet, in millilitres at size scale 1
    public FloatRange volumeMl = new(110f, 150f);
    // About how many tongues the sheet throws: the places where the blood is thicker and faster
    public FloatRange tongues = new(DefaultTongues, DefaultTongues);

    // Every probe is a raycast per frame until it hits, finds a surface for the blood to stop at, and leaves one decal there.
    // Across times along is the number of raycasts per frame for this sheet.
    public int probesAcross = 3;
    public int probesAlong = 4;

    // Whatever is not overridden comes from the burst
    public bool overrideEmission;
    public BloodEmissionSettings emission = new();

    public bool overrideDynamics;
    public BloodDynamicsSettings dynamics = new();

    public bool overrideTearing;
    public BloodTearingSettings tearing = new();

    public bool overrideVolume;
    public BloodVolumeSettings volume = new();

    public bool overrideStrands;
    public BloodStrandSettings strands = new();

    public bool overrideDrops;
    public BloodDropSettings drops = new();
}

/// <summary>Everything that describes one kind of burst: a template.</summary>
public class BloodBurstSettings
{
    public BloodSheetSettings[] sheets = [new()];

    // Size of the whole burst, multiplied with the scale given when it is emitted
    public FloatRange sizeScale = new(1f, 1f);

    // Emission, see BloodEmissionSettings. A sheet with its own emission is left out of the repeats and goes by its own pulses.
    public float emitDuration = 0.35f;
    public IntRange pulses = new(1, 1);
    public float pulseInterval = 0.6f;
    public FloatRange particleLifetime = new(1.5f, 3.5f);
    public float tailSpeed = 0.25f;
    public float tailVolume = BloodEmissionSettings.DefaultTailVolume;
    public float speedNoise = 0.5f;
    public float directionNoise = 0.3f;
    public float emitRadius = 0.012f;
    public float inheritVelocity = 1f;

    // Dynamics, see BloodDynamicsSettings
    public float viscosity = 12f;
    public float tension = 30f;
    public float drag = 0.2f;
    public float dropDragMm = 2f;
    public float gravity = 9.81f;
    public float turbulence = 1.2f;

    // Tearing, see BloodTearingSettings
    public float tearThicknessMm = 0.04f;
    public float tearGrowth = 2.5f;
    public float rimWidth = 1.5f;
    public float tearNoise = 0.8f;
    public float tearNoiseAcross = 9f;
    public float tearNoiseAlong = 4f;
    public float tailSpray;

    // Volume, see BloodVolumeSettings
    public float thicknessExaggeration = 14f;
    public float minThickness = 0.002f;
    public float maxThickness = 0.03f;
    public float rimBead = 0.004f;
    public float edgeThickness = BloodVolumeSettings.DefaultEdgeThickness;
    public float ripple = 0.5f;
    public float rimRounding = 1f;

    // Strands, see BloodStrandSettings
    public float strandVolume = 10f;
    public float strandDensity = 0.2f;
    public float maxStrandRadius = 0.006f;
    public float minStrandRadius = 0.0005f;
    public float beadLength = 0.02f;
    public float beadFrequency = 0.35f;

    // Drops, see BloodDropSettings
    public float dropletDensity = 0.18f;
    public FloatRange dropletSize = new(0.45f, 2.4f);
    public float dropletStretch = 0.0012f;
    public float dropletMaxStretch = 1.5f;

    // The values of the burst in the form a sheet has its own in, so that both can be read the same way.
    // A field added to one of the groups has to be added here too.
    public void CopyTo(BloodEmissionSettings target)
    {
        target.emitDuration = emitDuration;
        target.pulses = pulses;
        target.pulseInterval = pulseInterval;
        target.particleLifetime = particleLifetime;
        target.tailSpeed = tailSpeed;
        target.tailVolume = tailVolume;
        target.speedNoise = speedNoise;
        target.directionNoise = directionNoise;
        target.emitRadius = emitRadius;
        target.inheritVelocity = inheritVelocity;
    }

    public void CopyTo(BloodDynamicsSettings target)
    {
        target.viscosity = viscosity;
        target.tension = tension;
        target.drag = drag;
        target.dropDragMm = dropDragMm;
        target.gravity = gravity;
        target.turbulence = turbulence;
    }

    public void CopyTo(BloodTearingSettings target)
    {
        target.tearThicknessMm = tearThicknessMm;
        target.tearGrowth = tearGrowth;
        target.rimWidth = rimWidth;
        target.tearNoise = tearNoise;
        target.tearNoiseAcross = tearNoiseAcross;
        target.tearNoiseAlong = tearNoiseAlong;
        target.tailSpray = tailSpray;
    }

    public void CopyTo(BloodVolumeSettings target)
    {
        target.thicknessExaggeration = thicknessExaggeration;
        target.minThickness = minThickness;
        target.maxThickness = maxThickness;
        target.rimBead = rimBead;
        target.edgeThickness = edgeThickness;
        target.ripple = ripple;
        target.rimRounding = rimRounding;
    }

    public void CopyTo(BloodStrandSettings target)
    {
        target.strandVolume = strandVolume;
        target.strandDensity = strandDensity;
        target.maxStrandRadius = maxStrandRadius;
        target.minStrandRadius = minStrandRadius;
        target.beadLength = beadLength;
        target.beadFrequency = beadFrequency;
    }

    public void CopyTo(BloodDropSettings target)
    {
        target.dropletDensity = dropletDensity;
        target.dropletSize = dropletSize;
        target.dropletStretch = dropletStretch;
        target.dropletMaxStretch = dropletMaxStretch;
    }
}

/// <summary>Fixed once the system is created, and the same for every burst.</summary>
public class BloodSystemConfig
{
    // Particles along a sheet (emission time) and across it
    public int rows = 72;
    public int cols = 40;
    // Sheets that can be in the air at once. When all are in use, a new sheet takes over the oldest.
    public int maxSheets = 12;

    public const int BaseRows = 72;
    public const int BaseCols = 40;

    /// <summary>
    /// Sets rows and cols for a share of the triangles of the baseline grid: 1 is 72 x 40, 0.25 a quarter of its
    /// triangles, 3 three times as many.
    /// </summary>
    public void SetQuality(float quality)
    {
        var side = MathF.Sqrt(MathF.Max(quality, 0.01f));
        rows = Math.Max((int)MathF.Round(BaseRows * side), 8);
        cols = Math.Max((int)MathF.Round(BaseCols * side), 6);
    }

    public bool collisions = true;
    public int collisionMask = ~0;
    // How far around a probe hit the surface is taken to continue
    public float planeRadius = 1.4f;

    public Color thickColor = new(0.10f, 0.003f, 0.004f, 1f);
    public Color thinColor = new(0.30f, 0.010f, 0.010f, 1f);
    public Color specularColor = new(0.06f, 0.06f, 0.06f, 1f);
    public float smoothness = 0.9f;
    // Strands and drops are never drawn thinner than this many pixels
    public float minPixels = 1.2f;

    // Costs drawing the blood once more for every shadow map it falls into
    public bool castShadows = true;
}
