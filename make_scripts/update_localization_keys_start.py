#!/usr/bin/env python
# pylint: disable=C0103
"""Update Localization Keys (LOC class)"""
import os
import load_module

pj = os.path.join
pn = os.path.normpath

this_script_path = os.path.dirname(os.path.realpath(__file__))
main_path = pn(this_script_path+"/..")
update_localization_keys_script_path = pn(pj(main_path, '..', "playnite-common-plugin", "make_scripts", "update_localization_keys.py"))
update_localization_keys_script = load_module.load_module(update_localization_keys_script_path)

update_localization_keys_script.update_localization_keys(main_path)
