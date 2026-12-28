import os
import load_module

pj = os.path.join
pn = os.path.normpath

script_path = os.path.dirname(os.path.realpath(__file__))
main_path = pn(script_path+"/..")
FTL_script_path = pn(pj(main_path, '..', "playnite-common-plugin", "make_scripts", "convert_to_ftl.py"))
convertToFtl_script = load_module.load_module(FTL_script_path)

src_path = pj(main_path, "src")
config_path = pj(script_path, "config")
loc_path = pj(main_path, "Localization")
#convertToFtl(plugin_prefix, src_path, config_path, loc_path, convert_csharp = True, convert_3p = True, comment = ""):
convertToFtl_script.convertToFtl("Legendary", src_path, config_path, loc_path, True, True)
