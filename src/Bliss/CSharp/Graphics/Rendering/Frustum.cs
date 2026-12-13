using System.Numerics;
using Bliss.CSharp.Geometry;

namespace Bliss.CSharp.Graphics.Rendering;

public class Frustum {
    
    /// <summary>
    /// An array of planes used in various calculations or spatial operations.
    /// </summary>
    private Plane[] _planes;
    
    /// <summary>
    /// Initializes a new instance of the Frustum class.
    /// </summary>
    public Frustum() {
        this._planes = new Plane[6];
    }

    /// <summary>
    /// Extracts frustum planes from the view-projection matrix.
    /// </summary>
    public void Extract(Matrix4x4 viewProjection) {
        
        // LEFT
        this._planes[0] = Plane.Normalize(new Plane(
            viewProjection.M14 + viewProjection.M11,
            viewProjection.M24 + viewProjection.M21,
            viewProjection.M34 + viewProjection.M31,
            viewProjection.M44 + viewProjection.M41
        ));

        // RIGHT
        this._planes[1] = Plane.Normalize(new Plane(
            viewProjection.M14 - viewProjection.M11,
            viewProjection.M24 - viewProjection.M21,
            viewProjection.M34 - viewProjection.M31,
            viewProjection.M44 - viewProjection.M41
        ));

        // BOTTOM
        this._planes[2] = Plane.Normalize(new Plane(
            viewProjection.M14 + viewProjection.M12,
            viewProjection.M24 + viewProjection.M22,
            viewProjection.M34 + viewProjection.M32,
            viewProjection.M44 + viewProjection.M42
        ));

        // TOP
        this._planes[3] = Plane.Normalize(new Plane(
            viewProjection.M14 - viewProjection.M12,
            viewProjection.M24 - viewProjection.M22,
            viewProjection.M34 - viewProjection.M32,
            viewProjection.M44 - viewProjection.M42
        ));

        // NEAR
        this._planes[4] = Plane.Normalize(new Plane(
            viewProjection.M13,
            viewProjection.M23,
            viewProjection.M33,
            viewProjection.M43
        ));
        
        // FAR
        this._planes[5] = Plane.Normalize(new Plane(
            viewProjection.M14 - viewProjection.M13,
            viewProjection.M24 - viewProjection.M23,
            viewProjection.M34 - viewProjection.M33,
            viewProjection.M44 - viewProjection.M43
        ));
    }
    
    /// <summary>
    /// Checks if a point is inside the frustum.
    /// </summary>
    /// <param name="point">The point to check.</param>
    /// <returns>True if the point is inside or on the edge of the frustum, otherwise false.</returns>
    public bool IntersectsPoint(Vector3 point) {
        foreach (Plane plane in this._planes) {
            float distance = Plane.DotCoordinate(plane, point);
            
            if (distance < 0) {
                return false;
            }
        }
        
        return true;
    }
    
    /// <summary>
    /// Checks if a sphere intersects the frustum or lies inside it.
    /// </summary>
    /// <param name="center">The center of the sphere.</param>
    /// <param name="radius">The radius of the sphere.</param>
    /// <returns>False if the sphere is completely outside a frustum plane, otherwise true.</returns>
    public bool IntersectsSphere(Vector3 center, float radius) {
        foreach (Plane plane in this._planes) {
            float distance = Plane.DotCoordinate(plane, center);
            
            if (distance < -radius) {
                return false;
            }
        }
        
        return true;
    }
    
    /// <summary>
    /// Checks if an axis-aligned bounding box intersects the frustum or lies inside it.
    /// </summary>
    /// <param name="box">The bounding box to check.</param>
    /// <returns>False if the box is completely outside a frustum plane, otherwise true.</returns>
    public bool IntersectsBox(BoundingBox box) {
        foreach (Plane plane in this._planes) {
            bool allOutside = true;
            
            for (int i = 0; i < 8; i++) {
                float x = (i & 1) == 0 ? box.Min.X : box.Max.X;
                float y = (i & 2) == 0 ? box.Min.Y : box.Max.Y;
                float z = (i & 4) == 0 ? box.Min.Z : box.Max.Z;
                
                Vector3 corner = new Vector3(x, y, z);
                float distance = Plane.DotCoordinate(plane, corner);
                
                if (distance >= 0) {
                    allOutside = false;
                    break;
                }
            }
            
            if (allOutside) {
                return false;
            }
        }
        
        return true;
    }
    
    /// <summary>
    /// Checks if a rotated box intersects the frustum or lies inside it.
    /// </summary>
    /// <param name="box">The box before rotation.</param>
    /// <param name="origin">The point the box is rotated around.</param>
    /// <param name="rotation">The rotation of the box.</param>
    /// <returns>False if the box is completely outside a frustum plane, otherwise true.</returns>
    public bool IntersectsOrientedBox(BoundingBox box, Vector3 origin, Quaternion rotation) {
        Matrix4x4 world = Matrix4x4.CreateTranslation(-origin) *
                          Matrix4x4.CreateFromQuaternion(rotation) *
                          Matrix4x4.CreateTranslation(origin);
        
        return this.IntersectsOrientedBox(box, world);
    }
    
    /// <summary>
    /// Checks if a transformed box intersects the frustum or lies inside it.
    /// </summary>
    /// <param name="box">The box in local space.</param>
    /// <param name="world">The matrix that transforms the box into world space.</param>
    /// <returns>False if the box is completely outside a frustum plane, otherwise true.</returns>
    public bool IntersectsOrientedBox(BoundingBox box, Matrix4x4 world) {
        Vector3 center = Vector3.Transform((box.Min + box.Max) * 0.5F, world);
        Vector3 halfSize = (box.Max - box.Min) * 0.5F;
        
        // Vectors from the center to the box faces, in world space.
        Vector3 halfAxisX = Vector3.TransformNormal(Vector3.UnitX * halfSize.X, world);
        Vector3 halfAxisY = Vector3.TransformNormal(Vector3.UnitY * halfSize.Y, world);
        Vector3 halfAxisZ = Vector3.TransformNormal(Vector3.UnitZ * halfSize.Z, world);
        
        foreach (Plane plane in this._planes) {
            float radius = MathF.Abs(Vector3.Dot(plane.Normal, halfAxisX)) +
                           MathF.Abs(Vector3.Dot(plane.Normal, halfAxisY)) +
                           MathF.Abs(Vector3.Dot(plane.Normal, halfAxisZ));
            
            if (Plane.DotCoordinate(plane, center) + radius < 0.0F) {
                return false;
            }
        }
        
        return true;
    }
}