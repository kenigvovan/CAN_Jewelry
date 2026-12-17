using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;
using Vintagestory.API.Common;
using Vintagestory.API.Server;
using Vintagestory.GameContent;

namespace canjewelry.src.jewelry
{
    public class GemCuttingRecipeSystem
    {
        public class GemCuttingRecipeLoader : ModSystem
        {
            public override double ExecuteOrder()
            {
                return 1.0;
            }

            public override void Start(ICoreAPI api)
            {
                base.Start(api);
                canjewelry.gemCuttingRecipes = api.RegisterRecipeRegistry<RecipeRegistryGeneric<GemCuttingRecipe>>("gemcuttingrecipes").Recipes;
            }

            public override void AssetsLoaded(ICoreAPI api)
            {
                // Recipes reach the client through the registry sync.
                if (api.Side == EnumAppSide.Client)
                {
                    return;
                }
                LoadRecipes<GemCuttingRecipe>(api as ICoreServerAPI, "gemcuttingrecipes", "recipes/gemcutting", false, delegate (IRecipeBase r)
                {
                    r.RecipeId = canjewelry.gemCuttingRecipes.Count() + 1;
                    canjewelry.gemCuttingRecipes.Add(r as GemCuttingRecipe);
                });
            }

            private static void LoadRecipes<TRecipe>(ICoreServerAPI api, string name, string path, bool classExclusiveRecipes, Action<IRecipeBase> registerDelegate) where TRecipe : IRecipeBase
            {
                Dictionary<AssetLocation, JToken> files = api.Assets.GetMany<JToken>(api.Logger, path);
                int recipeQuantity = 0;

                int recipesLoaded = 0;
                int failedResolveCount = 0;

                foreach ((AssetLocation location, JToken content) in files)
                {
                    if (content is JObject recipeObject)
                    {
                        TRecipe parsedContent = recipeObject.ToObject<TRecipe>(location.Domain);
                        if (parsedContent == null)
                        {
                            api.Logger.Error($"Failed to parse {name} recipe: {location}");
                            continue;
                        }

                        LoadRecipe(api, location, parsedContent, classExclusiveRecipes, registerDelegate, loaded: ref recipesLoaded, failedResolveCount: ref failedResolveCount);
                        recipeQuantity++;
                    }
                    else if (content is JArray arrayOfRecipes)
                    {
                        foreach (JToken token in arrayOfRecipes)
                        {
                            TRecipe parsedContent = token.ToObject<TRecipe>(location.Domain);
                            if (parsedContent == null)
                            {
                                api.Logger.Error($"Failed to parse {name} recipe: {location}");
                                continue;
                            }

                            LoadRecipe(api, location, parsedContent, classExclusiveRecipes, registerDelegate, loaded: ref recipesLoaded, failedResolveCount: ref failedResolveCount);
                            recipeQuantity++;
                        }
                    }
                }

                if (failedResolveCount > 0)
                {
                    api.Logger.Event($"{recipeQuantity} {name} recipes loaded from {files.Count} files, failed to resolve {failedResolveCount} recipes");
                }
                else
                {
                    api.Logger.Event($"{recipeQuantity} {name} recipes loaded from {files.Count} files");
                }

                RecipeBase.CollectiblePreSearchResultsCache.Clear();
            }

            private static void LoadRecipe(ICoreServerAPI api, AssetLocation assetLocation, IRecipeBase recipe, bool classExclusiveRecipes, Action<IRecipeBase> registerDelegate, ref int loaded, ref int failedResolveCount)
            {
                if (!recipe.Enabled) return;

                if (!classExclusiveRecipes)
                {
                    recipe.RequiresTrait = null;
                }

                if (recipe.Name == null)
                {
                    recipe.Name = assetLocation;
                }

                recipe.OnParsed(api.World);

                IEnumerable<IRecipeBase> recipes = recipe.GenerateRecipesForAllIngredientCombinations(api.World);

                foreach (IRecipeBase subRecipe in recipes)
                {
                    if (subRecipe.Resolve(api.World, "RecipeLoader"))
                    {
                        registerDelegate.Invoke(subRecipe);
                        loaded++;
                    }
                    else
                    {
                        failedResolveCount++;
                    }
                }
            }
        }
    }
}
