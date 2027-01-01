/*
 * Copyright (c) Contributors, https://github.com/jonc/osboids
 * https://github.com/JakDaniels/OpenSimBirds
 * See CONTRIBUTORS.TXT for a full list of copyright holders.
 *
 * Redistribution and use in source and binary forms, with or without
 * modification, are permitted provided that the following conditions are met:
 *     * Redistributions of source code must retain the above copyright
 *       notice, this list of conditions and the following disclaimer.
 *     * Redistributions in binary form must reproduce the above copyright
 *       notice, this list of conditions and the following disclaimer in the
 *       documentation and/or other materials provided with the distribution.
 *     * Neither the name of the OpenSimulator Project nor the
 *       names of its contributors may be used to endorse or promote products
 *       derived from this software without specific prior written permission.
 *
 * THIS SOFTWARE IS PROVIDED BY THE DEVELOPERS ``AS IS'' AND ANY
 * EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE IMPLIED
 * WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
 * DISCLAIMED. IN NO EVENT SHALL THE CONTRIBUTORS BE LIABLE FOR ANY
 * DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES
 * (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES;
 * LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND
 * ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
 * (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE OF THIS
 * SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
 */

using System;
using log4net;
using OpenMetaverse;
using OpenSim.Framework;
using OpenSim.Region.Framework.Scenes;

namespace OpenSimBirds.Module.BirdsModule
{
	public class FlowMap
	{
		private static readonly ILog m_log = LogManager.GetLogger (System.Reflection.MethodBase.GetCurrentMethod ().DeclaringType);

		private Scene m_scene;
        private float[, ,] m_flowMap;
        private uint regionX;
        private uint regionY;
        private uint regionZ;
        private float regionBorder;
		public bool GetThings  (Scene m)
		{
			int cellsMarked = 0;

            // fill in the things
            foreach (EntityBase entity in m.GetEntities())
            {
                if (entity is SceneObjectGroup)
                {
                    SceneObjectGroup sog = (SceneObjectGroup)entity;

					var s = sog.AbsolutePosition;

                    //todo: ignore phantom
                    float fmaxX, fminX, fmaxY, fminY, fmaxZ, fminZ;
                    int maxX, minX, maxY, minY, maxZ, minZ;
                    sog.GetAxisAlignedBoundingBoxRaw(out fminX, out fmaxX, out fminY, out fmaxY, out fminZ, out fmaxZ);
					
                    minX = Convert.ToInt32(fminX) + (int) s.X + 2;
                    maxX = Convert.ToInt32(fmaxX) + (int) s.X + 2;
                    minY = Convert.ToInt32(fminY) + (int) s.Y + 2;
                    maxY = Convert.ToInt32(fmaxY) + (int) s.Y + 2;
                    minZ = Convert.ToInt32(fminZ) + (int) s.Z + 2;
                    maxZ = Convert.ToInt32(fmaxZ) + (int) s.Z + 2;

                    for (int x = minX; x < maxX; x++)
                    {
                        for (int y = minY; y < maxY; y++)
                        {
							for (int z = minZ; z <= maxZ; z++)
							{
								if (x >= 0 && x < regionX && y > 0 && y < regionY && z < regionZ && z >= 0)  // prim can be below 0!
								{
									m_flowMap[x, y, z] = 100f;
									cellsMarked++;
								}
							}
                        }
                    }
                }
            }
			m_log.InfoFormat("[OpenSimBirds]: FlowMap.GetThings marked {0} obstacle cells from {1} entities", cellsMarked, m.GetEntities().Length);
			return true;
        }
		public FlowMap (Scene scene, int maxHeight, float borderSize)
		{
			m_scene = scene;
            regionX = m_scene.RegionInfo.RegionSizeX;
            regionY = m_scene.RegionInfo.RegionSizeY;
            regionZ = (uint)maxHeight;
            regionBorder = borderSize;
            m_flowMap = new float[regionX, regionY, regionZ + 1];
		}
		
		public int LengthX {
			get {return (int)regionX;}
		}
		public int LengthY {
			get {return (int)regionY;}
		}
		public int LengthZ {
			get {return (int)regionZ;}
		}
        public float Border  {
            get {return regionBorder;}
            set {regionBorder = value;}
        }
		public void map(int x, int y, int  z)
		{
            m_flowMap[x, y, 0] = 100f;
        }
		public void Initialise() {
			//fill in the boundaries
			for( int x = 0; x < regionX; x++ ) {
				for( int y = 0; y < regionY; y++ ) {
					for (int z = 0; z <= 21; z++)		// include water
					{
						m_flowMap[x, y, z] = 100f;
					}
				}
			}
			for( int x = 0; x < regionX; x++ ) {
				for( int z = 0; z < regionZ; z++ ) {
					m_flowMap[x,0,z] = 100f;
					m_flowMap[x,regionY-1,z] = 100f;
				}
			}
			for( int y = 0; y < regionY; y++ ) {
				for( int z = 0; z < regionZ; z++ ) {
					m_flowMap[0,y,z] = 100f;                    
                    m_flowMap[regionX - 1, y, z] = 100f;
				}
			}
			
			//fill in the terrain
			for( int x = 0; x < regionX; x++ ) {
				for (int y = 0; y < regionY; y++)
				{
					int zMax = Convert.ToInt32(m_scene.GetGroundHeight(x, y)) + 2;	// need room to turn	
					if (zMax < regionZ)
					{
						for (int z = 0; z <= zMax; z++)
						{
							m_flowMap[x, y, z] = 100f;
                        }
					}					
				}
			}        
		}

        /// <summary>
        /// Lowest height birds may fly at: the water (and everything below it) is marked as an obstacle
        /// up to 21 m in Initialise. Terrain and prims above that are found by IsWithinObstacle.
        /// </summary>
        public const float MinHeight = 22f;

        public bool WouldHitObstacle (Vector3 currPos, Vector3 targetPos)
		{
			
			//fail fast
			if( MovesFurtherOut(currPos, targetPos) ) {
				return true;
			} else if( IsWithinObstacle(targetPos) ) {
                return true;
			} else if( IntersectsObstacle (currPos, targetPos) ) {
                return true;
			}
			
			return false;
		}
		
		/// <summary>
		/// How far outside the flying space a position is (0 inside): the region border applies to X and Y only;
		/// heights run from MinHeight to the maximum height. It used to treat everything below the border size
		/// as out of bounds too, so with a border above the maximum height there was nowhere legal to fly.
		/// </summary>
		public float OutsideDistance(Vector3 pos) {
			float d = 0f;
			d += MathF.Max(0f, regionBorder - pos.X) + MathF.Max(0f, pos.X - (regionX - regionBorder));
			d += MathF.Max(0f, regionBorder - pos.Y) + MathF.Max(0f, pos.Y - (regionY - regionBorder));
			d += MathF.Max(0f, MinHeight - pos.Z) + MathF.Max(0f, pos.Z - regionZ);
			return d;
		}

		public bool IsOutOfBounds(Vector3 targetPos) {
			return OutsideDistance(targetPos) > 0f;
		}

		/// <summary>
		/// True if going from currPos to pos leaves the flying space or goes further out of it. A bird that is
		/// already outside (in the border zone, or after the border was changed) may always head back in:
		/// treating that as blocked trapped birds at edges and corners, flipping direction every frame.
		/// </summary>
		private bool MovesFurtherOut(Vector3 currPos, Vector3 pos) {
			float outside = OutsideDistance(pos);
			return outside > 0f && outside >= OutsideDistance(currPos);
		}

		public bool IntersectsObstacle (Vector3 currPos, Vector3 targetPos)
		{
			
			// Ray trace the Vector and fail as soon as we hit something
			Vector3 direction = targetPos - currPos;
			float length = direction.Length();
			if (length <= 0f)
				return false;
			direction /= length;	// unit vector, so the loop below steps 1 m at a time up to targetPos (it used to step a whole look-ahead each time)
			// check every metre
			for( float i = 1f; i < length; i += 1f ) {
				Vector3 rayPos = currPos + ( direction * i );
				//give up if we go OOB on this ray
				if( MovesFurtherOut( currPos, rayPos ) ){ 
					return true;
				}
				else if( IsWithinObstacle( rayPos ) ) {
					return true;					
				}
			}
			
			return false;
		}
		
		public bool IsWithinObstacle( Vector3 targetPos ) {
			return IsWithinObstacle(Convert.ToInt32(targetPos.X), Convert.ToInt32(targetPos.Y),Convert.ToInt32(targetPos.Z));
		}
		
		public bool IsWithinObstacle( int x, int y, int z ) {
			
            if (x >= LengthX || y >= LengthY || z >= LengthZ)
            {
				return  true;
            }
            else if (x < 0 || y < 0 || z < 20)		// water
            {
				return  true;
			} else if (m_flowMap[x,y,z] > 50f) {
				return true;
			}
			return false;
		}
	}
	
	
}

