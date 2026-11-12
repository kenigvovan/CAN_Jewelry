using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Util;

namespace canjewelry.src.utils
{
    public static class RestrictionsPatches
    {
        /// <summary>
        /// One restriction with everything that does not depend on the collectible worked out
        /// once, instead of once per collectible.
        /// </summary>
        public sealed class Prepared
        {
            internal RestrictionData Data;
            internal string CanKey;
            internal string TransformKey;
            internal string[] GroupCodes;
            internal Dictionary<string, ModelTransform> Transformations;
        }

        /// <summary>Null when the key has no file name, which never patches anything.</summary>
        public static Prepared Prepare(KeyValuePair<string, RestrictionData> restrictionData, Dictionary<string, ModelTransform> transformationData)
        {
            // Restrictions are keyed "category/name" so two categories may share a file name, but the
            // attributes the displays look for are named after the file alone, capitalised -
            // canHeadware, onHeadwareTransform. Built from the whole key they came out as
            // "canclothes/headware" and no stand accepted anything any more.
            string name = restrictionData.Key[(restrictionData.Key.LastIndexOf('/') + 1)..];
            if (name.Length == 0) return null;
            string token = char.ToUpperInvariant(name[0]) + name[1..];
            RestrictionData data = restrictionData.Value;

            string[] groupCodes = null;
            if (data.GroupingCodes != null && data.GroupingCodes.Count > 0)
            {
                groupCodes = data.GroupingCodes.Values.Where(g => g != null).SelectMany(g => g).ToArray();
            }

            return new Prepared
            {
                Data = data,
                CanKey = "can" + token,
                TransformKey = "on" + token + "Transform",
                GroupCodes = groupCodes,
                Transformations = transformationData
            };
        }

        public static void PatchCollectibleWhitelist(CollectibleObject obj, KeyValuePair<string, RestrictionData> restrictionData, Dictionary<string, ModelTransform> transformationData)
        {
            Prepared prepared = Prepare(restrictionData, transformationData);
            if (prepared != null) PatchCollectibleWhitelist(obj, obj.Code.ToString(), prepared);
        }

        /// <param name="code">obj.Code.ToString(), computed once by the caller for all restrictions</param>
        public static void PatchCollectibleWhitelist(CollectibleObject obj, string code, Prepared restriction)
        {
            RestrictionData data = restriction.Data;

            if (data.BlacklistedCodes != null && WildcardUtil.Match(data.BlacklistedCodes, code)) return;

            bool shouldPatch = restriction.GroupCodes != null
                ? WildcardUtil.Match(restriction.GroupCodes, code)
                : obj.CheckTypedRestriction(data) || WildcardUtil.Match(data.CollectibleCodes, code);

            if (!shouldPatch) return;

            obj.EnsureAttributesNotNull();
            obj.Attributes.Token[restriction.CanKey] = JToken.FromObject(true);

            if (restriction.Transformations != null)
            {
                ModelTransform transformation = null;
                foreach (var pair in restriction.Transformations)
                {
                    if (WildcardUtil.Match(pair.Key, code)) { transformation = pair.Value; break; }
                }
                if (transformation != null)
                {
                    obj.Attributes.Token[restriction.TransformKey] = JToken.FromObject(transformation);
                }
            }
        }
    }
}
