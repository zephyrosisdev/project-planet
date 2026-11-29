using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Callbacks;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace MassiveArmy.EditorTools {
 // Runtime-only instanced foliage has no scene Renderer to advertise its shader
 // variant usage. Preserve that material's variants without keeping every shader.
 public sealed class SurvivalNatureBuildVariants:IProcessSceneWithReport {
  public int callbackOrder=>0;
  public void OnProcessScene(Scene scene,BuildReport report){
   if(report==null||SurvivalBuild.DedicatedBuildActive)return;
   var material=Resources.Load<Material>("MassiveArmy/SurvivalNatureInstanced");if(material==null)throw new BuildFailedException("Missing survival nature instancing material");
   var anchor=GameObject.CreatePrimitive(PrimitiveType.Cube);anchor.name="Survival nature shader variants";anchor.hideFlags=HideFlags.HideInHierarchy;Object.DestroyImmediate(anchor.GetComponent<Collider>());anchor.GetComponent<MeshRenderer>().sharedMaterial=material;anchor.SetActive(false);SceneManager.MoveGameObjectToScene(anchor,scene);
  }
 }
}
