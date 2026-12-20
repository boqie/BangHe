using System;
using System.Windows;
using System.Windows.Media;

namespace BangHe
{
    internal static class BaseballBat
    {
        static readonly int[,] Poses = {
            {0,19,29,25}, {2,16,46,-7}, {4,29,62,-41}, {8,26,63,-52},
            {10,24,51,-25}, {12,23,61,-20}, {14,23,12,84}, {16,34,4,91},
            {18,40,9,83}, {20,42,10,78}, {24,42,11,81}, {26,43,12,79},
            {28,43,5,85}, {30,31,9,83}, {32,24,72,8}, {34,16,67,-19},
            {36,22,57,-33}, {40,22,61,-8}, {42,29,64,-18}, {44,26,27,-18},
            {46,32,28,69}, {48,36,28,64}, {50,36,28,66}, {52,18,31,20},
            {54,18,29,0}, {56,58,39,29}, {58,57,51,24}, {60,29,33,51},
            {62,23,61,-38}, {64,22,70,-44}, {68,26,69,-32}, {70,34,62,-27},
            {72,61,51,32}, {74,74,25,11}, {76,72,34,13}, {80,71,30,15},
            {84,71,29,16}, {88,72,24,14}, {90,77,14,-73}, {92,17,65,-32},
            {94,24,14,73}, {96,40,5,91}, {98,58,7,93}, {100,79,32,-45},
            {102,78,35,-8}, {104,74,56,31}, {108,81,61,13}, {110,80,54,9},
            {112,62,18,-78}, {114,20,34,4}, {116,21,59,-42}, {118,19,47,-21},
            {120,21,48,-18}, {122,20,45,-15}, {124,25,39,-6}, {126,13,34,3},
            {128,16,36,7}, {132,17,36,3}, {136,17,36,6}, {140,15,37,5},
            {144,8,31,2}, {146,7,33,7}, {148,24,67,-34}, {150,74,49,26},
            {152,73,9,-80}, {154,66,21,-60}, {156,56,64,43}, {158,49,72,58},
            {160,11,81,-2}, {162,16,78,21}, {164,79,31,-12}, {166,64,64,33},
            {168,61,59,25}, {172,60,74,20}, {176,74,48,2}, {178,49,67,-29},
            {180,23,52,-31}, {182,16,26,2}, {184,79,15,-58}, {186,67,9,-81},
            {188,37,49,-29}, {190,33,34,-23}, {192,34,44,-17}, {194,34,57,-19},
            {196,38,64,-29}, {198,76,45,20}, {200,38,51,-27}, {202,41,48,-36},
            {204,31,65,-34}, {208,28,68,-31}, {210,23,60,-23}, {212,20,29,25},
            {214,19,29,25}
        };

        static readonly DrawingGroup Bat = CreateBat();

        static DrawingGroup CreateBat()
        {
            var drawing = new DrawingGroup();
            var wood = new LinearGradientBrush();
            wood.StartPoint = new Point(0,0);
            wood.EndPoint = new Point(1,0);
            wood.GradientStops.Add(new GradientStop(Color.FromRgb(159,72,24), 0));
            wood.GradientStops.Add(new GradientStop(Color.FromRgb(255,215,143), 0.28));
            wood.GradientStops.Add(new GradientStop(Color.FromRgb(228,147,65), 0.66));
            wood.GradientStops.Add(new GradientStop(Color.FromRgb(119,52,19), 1));
            var outline = new Pen(new SolidColorBrush(Color.FromRgb(76,36,19)), 0.7);
            using (var context = drawing.Open())
            {
                context.DrawGeometry(wood, outline, Geometry.Parse(
                    "M-1.6,6 L-1.6,-7 C-1.6,-17 -4.7,-19 -4.7,-30 L-4.9,-41 Q-4.9,-44 0,-44 Q4.9,-44 4.9,-41 L4.7,-30 C4.7,-19 1.6,-17 1.6,-7 L1.6,6 Z"));
                context.DrawGeometry(Brushes.Firebrick, null, Geometry.Parse(
                    "M-4.5,-38 Q0,-37 4.5,-38 L4.5,-35 Q0,-34 -4.5,-35Z M-4.4,-34 Q0,-33 4.4,-34 L4.4,-33 Q0,-32 -4.4,-33Z"));
                context.DrawGeometry(Brushes.SaddleBrown, null, Geometry.Parse(
                    "M1,-29 Q3,-26 1,-19 Q2,-26 1,-29 M-2,-30 Q-3,-25 -1,-22 Q-2,-26 -2,-30"));
                context.DrawRoundedRectangle(Brushes.DarkSlateGray, outline, new Rect(-1.9,-8,3.8,14), 1, 1);
                for (int band = -7; band < 6; band += 2)
                    context.DrawLine(new Pen(Brushes.Gray, 0.6), new Point(-1.6,band), new Point(1.6,band+1));
                context.DrawRoundedRectangle(wood, outline, new Rect(-2.8,5.5,5.6,2.4), 1, 1);
            }
            drawing.Freeze();
            return drawing;
        }

        public static ImageSource Compose(ImageSource frame, int index)
        {
            int pose = 0;
            while (pose + 2 < Poses.GetLength(0) && Poses[pose+1,0] <= index) pose++;
            double progress = (double)(index - Poses[pose,0]) / (Poses[pose+1,0] - Poses[pose,0]);
            Func<int,double> interpolate = column => Poses[pose,column] +
                progress * (Poses[pose+1,column] - Poses[pose,column]);
            var grip = new Point(interpolate(1), interpolate(2));
            double angle = interpolate(3);
            var bounds = new Rect(-13,-26,112,112);
            var drawing = new DrawingGroup { ClipGeometry = new RectangleGeometry(bounds) };
            using (var context = drawing.Open())
            {
                context.DrawRectangle(Brushes.Transparent, null, bounds);
                var body = new Rect(0,0,86,86);
                context.DrawImage(frame, body);
                context.PushTransform(new TranslateTransform(grip.X,grip.Y));
                context.PushTransform(new RotateTransform(angle));
                context.DrawDrawing(Bat);
                context.Pop();
                context.Pop();
                context.PushClip(new EllipseGeometry(grip,3.3,3.1));
                context.DrawImage(frame, body);
                context.Pop();
            }
            var image = new DrawingImage(drawing);
            image.Freeze();
            return image;
        }
    }
}
