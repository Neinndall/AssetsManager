using System;
using System.Collections.Generic;
using System.Numerics;

namespace AssetsManager.Utils.Viewport
{
    public struct Point3D : IEquatable<Point3D>
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }

        public Point3D(double x, double y, double z) { X = x; Y = y; Z = z; }

        public Vector3 ToVector3() => new((float)X, (float)Y, (float)Z);
        public static Point3D FromVector3(Vector3 v) => new(v.X, v.Y, v.Z);

        public static Point3D operator +(Point3D p, Vector3D v) => new(p.X + v.X, p.Y + v.Y, p.Z + v.Z);
        public static Point3D operator -(Point3D p, Vector3D v) => new(p.X - v.X, p.Y - v.Y, p.Z - v.Z);
        public static Vector3D operator -(Point3D a, Point3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static bool operator ==(Point3D a, Point3D b) => a.Equals(b);
        public static bool operator !=(Point3D a, Point3D b) => !a.Equals(b);

        public bool Equals(Point3D other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        public override bool Equals(object obj) => obj is Point3D p && Equals(p);
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);
        public override string ToString() => $"{X:F3}, {Y:F3}, {Z:F3}";
    }

    public struct Vector3D : IEquatable<Vector3D>
    {
        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }

        public Vector3D(double x, double y, double z) { X = x; Y = y; Z = z; }

        public double LengthSquared => X * X + Y * Y + Z * Z;
        public double Length => Math.Sqrt(LengthSquared);

        public void Normalize()
        {
            double len = Length;
            if (len > 1e-12) { X /= len; Y /= len; Z /= len; }
        }

        public Vector3 ToVector3() => new((float)X, (float)Y, (float)Z);
        public static Vector3D FromVector3(Vector3 v) => new(v.X, v.Y, v.Z);

        public static double DotProduct(Vector3D a, Vector3D b) => a.X * b.X + a.Y * b.Y + a.Z * b.Z;
        public static Vector3D CrossProduct(Vector3D a, Vector3D b) => new(
            a.Y * b.Z - a.Z * b.Y,
            a.Z * b.X - a.X * b.Z,
            a.X * b.Y - a.Y * b.X);

        public static Vector3D operator +(Vector3D a, Vector3D b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static Vector3D operator -(Vector3D a, Vector3D b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector3D operator -(Vector3D v) => new(-v.X, -v.Y, -v.Z);
        public static Vector3D operator *(Vector3D v, double s) => new(v.X * s, v.Y * s, v.Z * s);
        public static Vector3D operator *(double s, Vector3D v) => new(v.X * s, v.Y * s, v.Z * s);
        public static Vector3D operator /(Vector3D v, double s) => new(v.X / s, v.Y / s, v.Z / s);
        public static bool operator ==(Vector3D a, Vector3D b) => a.Equals(b);
        public static bool operator !=(Vector3D a, Vector3D b) => !a.Equals(b);

        public bool Equals(Vector3D other) => X.Equals(other.X) && Y.Equals(other.Y) && Z.Equals(other.Z);
        public override bool Equals(object obj) => obj is Vector3D v && Equals(v);
        public override int GetHashCode() => HashCode.Combine(X, Y, Z);
        public override string ToString() => $"{X:F3}, {Y:F3}, {Z:F3}";
    }

    public struct Rect3D
    {
        public static readonly Rect3D Empty = new() { IsEmpty = true };

        public double X { get; set; }
        public double Y { get; set; }
        public double Z { get; set; }
        public double SizeX { get; set; }
        public double SizeY { get; set; }
        public double SizeZ { get; set; }
        public bool IsEmpty { get; private set; }

        public Rect3D(double x, double y, double z, double sizeX, double sizeY, double sizeZ)
        {
            X = x; Y = y; Z = z;
            SizeX = Math.Max(0, sizeX);
            SizeY = Math.Max(0, sizeY);
            SizeZ = Math.Max(0, sizeZ);
            IsEmpty = false;
        }

        public Point3D Location => new(X, Y, Z);

        public void Union(Point3D p)
        {
            if (IsEmpty)
            {
                X = p.X; Y = p.Y; Z = p.Z;
                SizeX = SizeY = SizeZ = 0;
                IsEmpty = false;
                return;
            }

            double minX = Math.Min(X, p.X), maxX = Math.Max(X + SizeX, p.X);
            double minY = Math.Min(Y, p.Y), maxY = Math.Max(Y + SizeY, p.Y);
            double minZ = Math.Min(Z, p.Z), maxZ = Math.Max(Z + SizeZ, p.Z);
            X = minX; Y = minY; Z = minZ;
            SizeX = maxX - minX; SizeY = maxY - minY; SizeZ = maxZ - minZ;
        }

        public void Union(Rect3D other)
        {
            if (other.IsEmpty) return;
            if (IsEmpty) { this = other; return; }
            Union(new Point3D(other.X, other.Y, other.Z));
            Union(new Point3D(other.X + other.SizeX, other.Y + other.SizeY, other.Z + other.SizeZ));
        }
    }

    public sealed class Point3DCollection : List<Point3D>
    {
        public Point3DCollection() { }
        public Point3DCollection(int capacity) : base(capacity) { }
        public Point3DCollection(IEnumerable<Point3D> items) : base(items) { }
        public bool CanFreeze => false;
        public void Freeze() { }
    }

    public sealed class Vector3DCollection : List<Vector3D>
    {
        public Vector3DCollection() { }
        public Vector3DCollection(int capacity) : base(capacity) { }
        public Vector3DCollection(IEnumerable<Vector3D> items) : base(items) { }
        public bool CanFreeze => false;
        public void Freeze() { }
    }

    public sealed class PointCollection : List<Avalonia.Point>
    {
        public PointCollection() { }
        public PointCollection(int capacity) : base(capacity) { }
        public PointCollection(IEnumerable<Avalonia.Point> items) : base(items) { }
        public bool CanFreeze => false;
        public void Freeze() { }
    }

    public sealed class Int32Collection : List<int>
    {
        public Int32Collection() { }
        public Int32Collection(int capacity) : base(capacity) { }
        public Int32Collection(IEnumerable<int> items) : base(items) { }
        public bool CanFreeze => false;
        public void Freeze() { }
    }

    public sealed class MeshGeometry3D
    {
        public Point3DCollection Positions { get; set; } = new();
        public Vector3DCollection Normals { get; set; } = new();
        public PointCollection TextureCoordinates { get; set; } = new();
        public Int32Collection TriangleIndices { get; set; } = new();

        public Rect3D Bounds
        {
            get
            {
                if (Positions == null || Positions.Count == 0) return Rect3D.Empty;
                var b = Rect3D.Empty;
                for (int i = 0; i < Positions.Count; i++) b.Union(Positions[i]);
                return b;
            }
        }

        public void Freeze() { }
    }

    public sealed class GeometryModel3D
    {
        public GeometryModel3D() { }
        public GeometryModel3D(MeshGeometry3D geometry, object material = null)
        {
            Geometry = geometry;
            Material = material;
        }

        public MeshGeometry3D Geometry { get; set; }
        public object Material { get; set; }
        public object BackMaterial { get; set; }
        public Rect3D Bounds => Geometry?.Bounds ?? Rect3D.Empty;
    }

    public abstract class Transform3D
    {
        public abstract Matrix4x4 Value { get; }
        public Point3D Transform(Point3D point)
        {
            var v = Vector3.Transform(point.ToVector3(), Value);
            return Point3D.FromVector3(v);
        }
        public Vector3D Transform(Vector3D vector)
        {
            var v = Vector3.TransformNormal(vector.ToVector3(), Value);
            return Vector3D.FromVector3(v);
        }
    }

    public sealed class TranslateTransform3D : Transform3D
    {
        public double OffsetX { get; set; }
        public double OffsetY { get; set; }
        public double OffsetZ { get; set; }
        public TranslateTransform3D() { }
        public TranslateTransform3D(double x, double y, double z) { OffsetX = x; OffsetY = y; OffsetZ = z; }
        public override Matrix4x4 Value => Matrix4x4.CreateTranslation((float)OffsetX, (float)OffsetY, (float)OffsetZ);
    }

    public sealed class ScaleTransform3D : Transform3D
    {
        public double ScaleX { get; set; } = 1;
        public double ScaleY { get; set; } = 1;
        public double ScaleZ { get; set; } = 1;
        public ScaleTransform3D() { }
        public ScaleTransform3D(double sx, double sy, double sz) { ScaleX = sx; ScaleY = sy; ScaleZ = sz; }
        public override Matrix4x4 Value => Matrix4x4.CreateScale((float)ScaleX, (float)ScaleY, (float)ScaleZ);
    }

    public sealed class AxisAngleRotation3D
    {
        public Vector3D Axis { get; set; } = new(0, 1, 0);
        public double Angle { get; set; }
        public AxisAngleRotation3D() { }
        public AxisAngleRotation3D(Vector3D axis, double angle) { Axis = axis; Angle = angle; }
    }

    public sealed class RotateTransform3D : Transform3D
    {
        public AxisAngleRotation3D Rotation { get; set; } = new();
        public RotateTransform3D() { }
        public RotateTransform3D(AxisAngleRotation3D rotation) { Rotation = rotation ?? new(); }
        public override Matrix4x4 Value
        {
            get
            {
                if (Rotation == null || Math.Abs(Rotation.Angle) < 1e-9) return Matrix4x4.Identity;
                var axis = Vector3.Normalize(Rotation.Axis.ToVector3());
                if (float.IsNaN(axis.X)) return Matrix4x4.Identity;
                return Matrix4x4.CreateFromAxisAngle(axis, (float)(Rotation.Angle * Math.PI / 180.0));
            }
        }
    }

    public sealed class Transform3DGroup : Transform3D
    {
        public List<Transform3D> Children { get; } = new();
        public override Matrix4x4 Value
        {
            get
            {
                var m = Matrix4x4.Identity;
                for (int i = 0; i < Children.Count; i++)
                {
                    if (Children[i] != null) m *= Children[i].Value;
                }
                return m;
            }
        }
    }

    public sealed class ModelVisual3D
    {
        public object Content { get; set; }
        public Transform3D Transform { get; set; }
        public List<ModelVisual3D> Children { get; } = new();
    }

    public abstract class ProjectionCamera
    {
        public Point3D Position { get; set; }
        public Vector3D LookDirection { get; set; } = new(0, 0, -1);
        public Vector3D UpDirection { get; set; } = new(0, 1, 0);
        public double NearPlaneDistance { get; set; } = 1.0;
        public double FarPlaneDistance { get; set; } = 100000.0;
    }

    public sealed class PerspectiveCamera : ProjectionCamera
    {
        public double FieldOfView { get; set; } = 45.0;
        public PerspectiveCamera() { }
        public PerspectiveCamera(Point3D position, Vector3D lookDirection, Vector3D upDirection, double fieldOfView)
        {
            Position = position;
            LookDirection = lookDirection;
            UpDirection = upDirection;
            FieldOfView = fieldOfView;
        }
    }

    public sealed class OrthographicCamera : ProjectionCamera
    {
        public double Width { get; set; } = 300.0;
        public OrthographicCamera() { }
        public OrthographicCamera(Point3D position, Vector3D lookDirection, Vector3D upDirection, double width)
        {
            Position = position;
            LookDirection = lookDirection;
            UpDirection = upDirection;
            Width = width;
        }
    }

    public sealed class Viewport3D
    {
        public ProjectionCamera Camera { get; set; }
        public List<ModelVisual3D> Children { get; } = new();
    }
}
