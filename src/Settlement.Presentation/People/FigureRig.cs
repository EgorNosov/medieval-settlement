using Settlement.Presentation.Iso;

namespace Settlement.Presentation.People;

/// <summary>
/// Joint positions of the biped rig for one body type, one pose and one facing, in metres from the
/// point between the feet (Z up). Shapes hang their primitives on these points; nothing here knows
/// about pixels.
/// </summary>
internal sealed class FigureRig
{
    public readonly BuildShape Build;
    public readonly Vec3 Forward, Right, Up;
    /// <summary>Torso axis (leaning with the pose).</summary>
    public readonly Vec3 TorsoUp;
    public readonly Vec3 Pelvis, Waist, Chest, NeckBase, HeadCentre;
    public readonly Vec3 HipL, HipR, KneeL, KneeR, AnkleL, AnkleR;
    public readonly Vec3 ShoulderL, ShoulderR, ElbowL, ElbowR, HandL, HandR;
    /// <summary>Direction of the right forearm (tools lie along it, turned by the grip).</summary>
    public readonly Vec3 ForearmR, ForearmL;
    public readonly double Grip;

    // Derived lengths and radii.
    public readonly double HeadHeight, HeadRadiusSide, HeadRadiusFront, HeadRadiusUp;
    public readonly double LegLength, TorsoLength, NeckLength, ArmLength;
    public readonly double ThighRadius, ShinRadius, UpperArmRadius, ForearmRadius, HandRadius, FootLength;
    public readonly double ChestSide, ChestFront, ChestUp, HipSide, HipFront, HipUp;

    public FigureRig(BuildShape b, double[] pose, Facing facing)
    {
        Build = b;
        double J(Joint j) => pose[(int)j];
        double Rad(Joint j) => J(j) * Math.PI / 180;

        var yaw = (int)facing * Math.PI / 2;
        Forward = new Vec3(Math.Cos(yaw), Math.Sin(yaw), 0);
        Up = new Vec3(0, 0, 1);
        Right = Vec3.Cross(Forward, Up).Normalized();
        // A twist turns the shoulders a little against the hips (walking).
        var twist = Rad(Joint.Twist);
        var shoulderRight = (Right * Math.Cos(twist) + Forward * Math.Sin(twist)).Normalized();

        var h = b.Height;
        HeadHeight = h * b.Head;
        NeckLength = h * 0.035;
        LegLength = h * b.Legs;
        TorsoLength = h - LegLength - NeckLength - HeadHeight;
        ArmLength = h * b.Arms;
        var k = h / 1.72;
        ThighRadius = b.Hips * 0.24 * b.Limbs;
        ShinRadius = ThighRadius * 0.7;
        UpperArmRadius = 0.048 * b.Limbs * Math.Sqrt(k) * (b.Shoulders / 0.42 * 0.6 + 0.4);
        ForearmRadius = UpperArmRadius * 0.85;
        HandRadius = 0.045 * b.Hands * Math.Sqrt(k);
        FootLength = 0.25 * b.Feet * k;
        HeadRadiusUp = HeadHeight * 0.5;
        HeadRadiusFront = HeadHeight * 0.47;
        HeadRadiusSide = HeadHeight * 0.42 * b.HeadWidth;
        ChestSide = b.Shoulders * 0.46;
        ChestFront = b.Shoulders * 0.29 * b.Chest;
        ChestUp = TorsoLength * 0.36;
        HipSide = b.Hips * 0.6;
        HipFront = b.Hips * 0.42 + b.Belly * 0.1;
        HipUp = TorsoLength * 0.3;

        var lean = Rad(Joint.Lean);
        TorsoUp = (Up * Math.Cos(lean) + Forward * Math.Sin(lean)).Normalized();
        Pelvis = Up * (LegLength * (1 - J(Joint.Drop)) + J(Joint.Bob) * h);
        Waist = Pelvis + TorsoUp * (TorsoLength * 0.2);
        Chest = Pelvis + TorsoUp * (TorsoLength * 0.64);
        NeckBase = Pelvis + TorsoUp * TorsoLength;
        var headUp = (Up * Math.Cos(lean * 0.6 + Rad(Joint.HeadTilt)) + Forward * Math.Sin(lean * 0.6 + Rad(Joint.HeadTilt))).Normalized();
        HeadCentre = NeckBase + headUp * (NeckLength + HeadRadiusUp * 0.92);

        // Legs: the thigh swings forward by Leg, the shin bends back by Knee.
        Vec3 Sagittal(double a) => Forward * Math.Sin(a) - Up * Math.Cos(a);
        HipL = Pelvis - Right * (b.Hips * 0.32);
        HipR = Pelvis + Right * (b.Hips * 0.32);
        var thigh = LegLength * 0.5;
        var shin = LegLength * 0.47;
        KneeL = HipL + Sagittal(Rad(Joint.LegL)) * thigh;
        KneeR = HipR + Sagittal(Rad(Joint.LegR)) * thigh;
        AnkleL = KneeL + Sagittal(Rad(Joint.LegL) - Rad(Joint.KneeL)) * shin;
        AnkleR = KneeR + Sagittal(Rad(Joint.LegR) - Rad(Joint.KneeR)) * shin;

        // Arms: pitch Arm from hanging (0) through forward (90) to overhead (180), the torso's lean
        // added; Out lifts the arm sideways; the elbow bends the forearm further forward.
        var shoulderTop = NeckBase - TorsoUp * (TorsoLength * 0.07);
        ShoulderL = shoulderTop - shoulderRight * (b.Shoulders * 0.5 - UpperArmRadius * 0.6);
        ShoulderR = shoulderTop + shoulderRight * (b.Shoulders * 0.5 - UpperArmRadius * 0.6);
        Vec3 ArmDir(double pitch, double outward, Vec3 side) =>
            (Sagittal(pitch + lean) * Math.Cos(outward) + side * Math.Sin(outward)).Normalized();
        // Arms hang a little away from the body so wide torsos (dwarves) do not swallow them.
        var rest = Math.Atan2(ChestSide * 0.35, ArmLength);
        var upper = ArmLength * 0.5;
        var fore = ArmLength * 0.45;
        var upperL = ArmDir(Rad(Joint.ArmL), rest + Rad(Joint.OutL), -shoulderRight);
        var upperR = ArmDir(Rad(Joint.ArmR), rest + Rad(Joint.OutR), shoulderRight);
        ElbowL = ShoulderL + upperL * upper;
        ElbowR = ShoulderR + upperR * upper;
        ForearmL = ArmDir(Rad(Joint.ArmL) + Rad(Joint.ElbowL), (rest + Rad(Joint.OutL)) * 0.6, -shoulderRight);
        ForearmR = ArmDir(Rad(Joint.ArmR) + Rad(Joint.ElbowR), (rest + Rad(Joint.OutR)) * 0.6, shoulderRight);
        HandL = ElbowL + ForearmL * fore;
        HandR = ElbowR + ForearmR * fore;
        Grip = Rad(Joint.Grip);
    }

    /// <summary>Direction a tool in the right hand points: the forearm turned forward by the grip angle.</summary>
    public Vec3 ToolDirection
    {
        get
        {
            // Rotate the forearm direction about the right axis by the grip angle.
            var axis = Right;
            var v = ForearmR;
            var cos = Math.Cos(Grip);
            var sin = Math.Sin(Grip);
            // Rodrigues' rotation; positive grip tips the tool forward-up.
            var r = v * cos + Vec3.Cross(axis, v) * -sin + axis * (Vec3.Dot(axis, v) * (1 - cos));
            return r.Normalized();
        }
    }

    /// <summary>Point between the hands (loads, books, two-handed tools).</summary>
    public Vec3 HandsMid => (HandL + HandR) * 0.5;
}
