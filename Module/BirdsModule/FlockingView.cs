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
using System.Collections.Generic;
using OpenMetaverse;
using OpenSim.Framework;
using OpenSim.Region.Framework.Scenes;
using log4net;

namespace OpenSimBirds.Module.BirdsModule
{
	public class FlockingView
	{
        private static readonly ILog m_log = LogManager.GetLogger(System.Reflection.MethodBase.GetCurrentMethod().DeclaringType);
        private Scene m_scene;
		private UUID m_owner;
        private String m_name;
		private String m_birdPrim;
		
		
		private Dictionary<string, SceneObjectGroup> m_sogMap = new Dictionary<string, SceneObjectGroup> ();

		// heading and bank each bird had at its last update, for banking into turns
		private readonly Dictionary<string, (float Yaw, float Roll)> m_attitude = new ();

		private const float MaxPitch = MathF.PI / 4f;   // nose up/down at most 45 degrees
		private const float MaxRoll = MathF.PI / 4f;    // bank at most 45 degrees
		private const float BankPerTurn = 5f;           // radians of bank per radian of heading change per update
		private const float BankSmoothing = 0.2f;       // share of the way to the target bank taken each update
				
		public FlockingView (String moduleName, Scene scene)
		{
            m_name = moduleName;
            m_scene = scene;	
		}
		
		public void PostInitialize (UUID owner)
		{
			m_owner = owner;
		}
		
		// log each bird prim added or removed (BirdsDebug / birds-debug)
		public bool Debug { get; set; }

		public String BirdPrim {
            get { return m_birdPrim; }
			set{ m_birdPrim = value;}
		}

		public void Clear ()
		{
            //trash everything we have
            foreach (string name in m_sogMap.Keys)
            {
                if (Debug) m_log.InfoFormat("[{0}]: Removing prim {1} from region {2}", m_name, name, m_scene.RegionInfo.RegionName);
                SceneObjectGroup sog = m_sogMap[name];
                m_scene.DeleteSceneObject(sog, false);
            }
            m_sogMap.Clear();
            m_attitude.Clear();
            m_scene.ForceClientUpdate();
 		}

        public void Render(List<Bird> birds)
		{
			foreach (Bird bird in birds) {
				DrawBird (bird);
			}
		}
		
		private void DrawBird (Bird bird)
		{
			SceneObjectPart existing = m_scene.GetSceneObjectPart (bird.Id);

			SceneObjectGroup sog;
            SceneObjectPart rootPart;

			if (existing == null) {
                if (Debug) m_log.InfoFormat("[{0}]: Adding prim {1} in region {2}", m_name, bird.Id, m_scene.RegionInfo.RegionName);
                SceneObjectGroup group = findByName (m_birdPrim);
				sog = CopyPrim (group, bird.Id);
                rootPart = sog.RootPart;
                rootPart.AddFlag(PrimFlags.Temporary);
                rootPart.AddFlag(PrimFlags.Phantom);
                //set prim to phantom
                //sog.UpdatePrimFlags(rootPart.LocalId, false, false, true, false);
				m_sogMap [bird.Id] = sog;
				m_scene.AddNewSceneObject (sog, false);
                // Fire script on_rez
                sog.CreateScriptInstances(0, true, m_scene.DefaultScriptEngine, 1);
                rootPart.ParentGroup.ResumeScripts();
                rootPart.ScheduleFullUpdate();
                sog.DetachFromBackup();            
            } else {
				sog = existing.ParentGroup;
                m_sogMap[bird.Id] = sog;
                //rootPart = sog.RootPart;
                //set prim to phantom
                //sog.UpdatePrimFlags(rootPart.LocalId, false, false, true, false);
			}
			
			Quaternion rotation = CalcAttitude (bird);
			sog.UpdateGroupRotationPR( bird.Location, rotation);
		}

		/// <summary>
		/// Points the bird (which flies along its local +X with +Z up) along its velocity, building the
		/// rotation from heading, pitch and roll so it can never end up on its back: heading is free,
		/// pitch is limited to MaxPitch and the roll is a bank into the turn of at most MaxRoll.
		/// </summary>
		private Quaternion CalcAttitude (Bird bird)
		{
			Vector3 v = bird.Velocity;
			float horizontal = MathF.Sqrt (v.X * v.X + v.Y * v.Y);

			bool known = m_attitude.TryGetValue (bird.Id, out var last);
			// keep the last heading while (almost) hovering or climbing straight up, where it is undefined
			// only trust the heading when moving across the ground is a real part of the speed: near-vertical
			// movement gives a tiny, wandering sideways speed and made the bird swing from side to side
			float yaw = horizontal > 1e-3f && horizontal > 0.2f * v.Length () ? MathF.Atan2 (v.Y, v.X) : (known ? last.Yaw : 0f);
			float pitch = Math.Clamp (MathF.Atan2 (v.Z, horizontal), -MaxPitch, MaxPitch);

			float roll = 0f;
			if (known) {
				float turn = yaw - last.Yaw;   // positive = turning left (anticlockwise seen from above)
				if (turn > MathF.PI) turn -= 2f * MathF.PI;
				else if (turn < -MathF.PI) turn += 2f * MathF.PI;
				// left turn: left wing down, which is a negative roll about the forward axis
				float target = Math.Clamp (-turn * BankPerTurn, -MaxRoll, MaxRoll);
				roll = last.Roll + (target - last.Roll) * BankSmoothing;
			}
			m_attitude [bird.Id] = (yaw, roll);

			return FromHeadingPitchRoll (yaw, pitch, roll);
		}

		/// <summary>
		/// Rotation taking local +X to the heading (yaw about world Z, pitch up from the horizontal) and then
		/// rolling about that forward axis (positive roll lifts the left wing, +Y).
		/// </summary>
		internal static Quaternion FromHeadingPitchRoll (float yaw, float pitch, float roll)
		{
			float cy = MathF.Cos (yaw), sy = MathF.Sin (yaw);
			float cp = MathF.Cos (pitch), sp = MathF.Sin (pitch);
			float cr = MathF.Cos (roll), sr = MathF.Sin (roll);

			Vector3 fwd = new (cp * cy, cp * sy, sp);
			Vector3 left0 = new (-sy, cy, 0f);
			Vector3 up0 = Vector3.Cross (fwd, left0);
			Vector3 left = left0 * cr + up0 * sr;
			Vector3 up = up0 * cr - left0 * sr;

			// rotation matrix with columns fwd, left, up, turned into a quaternion
			float m00 = fwd.X, m10 = fwd.Y, m20 = fwd.Z;
			float m01 = left.X, m11 = left.Y, m21 = left.Z;
			float m02 = up.X, m12 = up.Y, m22 = up.Z;
			float trace = m00 + m11 + m22;
			Quaternion q;
			if (trace > 0f) {
				float s = MathF.Sqrt (trace + 1f) * 2f;
				q = new Quaternion ((m21 - m12) / s, (m02 - m20) / s, (m10 - m01) / s, 0.25f * s);
			} else if (m00 > m11 && m00 > m22) {
				float s = MathF.Sqrt (1f + m00 - m11 - m22) * 2f;
				q = new Quaternion (0.25f * s, (m01 + m10) / s, (m02 + m20) / s, (m21 - m12) / s);
			} else if (m11 > m22) {
				float s = MathF.Sqrt (1f + m11 - m00 - m22) * 2f;
				q = new Quaternion ((m01 + m10) / s, 0.25f * s, (m12 + m21) / s, (m02 - m20) / s);
			} else {
				float s = MathF.Sqrt (1f + m22 - m00 - m11) * 2f;
				q = new Quaternion ((m02 + m20) / s, (m12 + m21) / s, 0.25f * s, (m10 - m01) / s);
			}
			q.Normalize ();
			return q;
		}

		private SceneObjectGroup CopyPrim (SceneObjectGroup prim, string name)
		{
			SceneObjectGroup copy = prim.Copy (true);
			copy.Name = name;
			copy.DetachFromBackup ();
			return copy;
		}
		
		private SceneObjectGroup findByName (string name)
		{
			SceneObjectGroup retVal = null;
			foreach (EntityBase e in m_scene.GetEntities()) {
				if (e.Name == name) {
					retVal = (SceneObjectGroup)e;
					break;
				}
			}
			// can't find it so make a default one
			if (retVal == null) {
                m_log.InfoFormat("[{0}]: Prim named {1} was not found in region {2}. Making default wooden sphere.", m_name, name, m_scene.RegionInfo.RegionName);
				retVal = MakeDefaultPrim (name);
			}

            return retVal;
		}

		private SceneObjectGroup MakeDefaultPrim (string name)
		{
			PrimitiveBaseShape shape = PrimitiveBaseShape.CreateSphere ();
  			shape.Scale = new Vector3 (2.0f, 2.0f, 2.0f);

            SceneObjectGroup prim = new SceneObjectGroup(m_owner, new Vector3((float)m_scene.RegionInfo.RegionSizeX / 2, (float)m_scene.RegionInfo.RegionSizeY / 2, 25f), shape);
			prim.Name = name;
			prim.DetachFromBackup ();
			m_scene.AddNewSceneObject (prim, false);

			return prim;
		}


        public SceneObjectGroup MakeDefaultBox(string name, Vector3 pos)
        {
            PrimitiveBaseShape shape = PrimitiveBaseShape.CreateBox();
            shape.Scale = new Vector3(1.0f, 1.0f, 1.0f);

            SceneObjectGroup prim = new SceneObjectGroup(m_owner, new Vector3(), shape);
            prim.Name = name;
            prim.DetachFromBackup();
            m_scene.AddNewSceneObject(prim, false);

            return prim;
        }
    }
}

