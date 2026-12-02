# frozen_string_literal: true

require_relative 'test_helper'
require_relative 'support/fake_sketchup'
%w[settings materials su_canvas model_index editing asset_insert].each do |f|
  require File.join(SdpTest::ROOT, 'sketchup-site-design-pro', 'src', 'pb_site_design_pro', 'sketchup', f)
end

# Traffic signs from the user's SketchUp sign set: the catalogue, the models and their placement.
class TestTrafficSigns < Minitest::Test
  include SdpTest
  DICT = 'SiteDesignPro'
  ASSETS = File.join(ROOT, 'sketchup-site-design-pro', 'src', 'pb_site_design_pro', 'Assets')

  def signs
    @signs ||= catalog_json('traffic-signs.json')['signs']
  end

  def lib
    @lib ||= AssetLibrary.new(ASSETS, File.join(SHARED, 'catalog'))
  end

  def test_every_sign_has_its_model_and_is_a_choice_of_the_type
    assert_operator signs.length, :>=, 150
    ids = signs.map { |s| s['id'] }
    assert_equal ids.uniq, ids
    ids.each { |id| assert File.file?(File.join(TrafficSigns.dir, "#{id}.skp")), "nema modela za #{id}" }
    type = catalog_json('element-types.json')['types'].find { |t| t['id'] == TrafficSigns::TYPE_ID }
    param = type['parameters'].find { |p| p['key'] == TrafficSigns::PARAM }
    assert_equal ['none'] + ids, param['options']
    labels = catalog_json('builders.json')['optionLabels']
    signs.each { |s| assert_equal s['name'], labels[s['id']] }
    groups = catalog_json('traffic-signs.json')['groups'].map { |g| g['id'] }
    assert_equal groups.sort, signs.map { |s| s['group'] }.uniq.sort
  end

  def test_the_front_view_is_inside_the_sign_and_above_the_ground
    signs.each do |s|
      f = s['face']
      assert_operator f['right'] - f['left'], :>, 100, s['id']
      assert_operator f['bottom'], :>=, 0, s['id']
      refute_empty s['layers'], s['id']
      s['layers'].each { |l| l['faces'].each { |face| face.each { |loop| assert_operator loop.length, :>=, 3, s['id'] } } }
    end
  end

  def test_the_model_library_lists_every_sign_with_its_picture
    index = TrafficSigns.add_to_index(lib.index_data, { TrafficSigns.key('krivina-nalijevo') => 2 }, File.join(SHARED, 'catalog'))
    folder = index['folders'].last
    assert_equal [TrafficSigns::FOLDER, signs.length], [folder['id'], folder['count']]
    entries = index['assets'].select { |a| a['folder'] == TrafficSigns::FOLDER }
    assert_equal signs.map { |s| s['id'] }, entries.map { |a| a['sign'] }
    assert_equal entries.length, entries.map { |a| a['key'] }.uniq.length
    assert(entries.all? { |a| a['assetId'] == TrafficSigns::TYPE_ID && a['hasModel'] })
    groups = catalog_json('traffic-signs.json')['groups'].map { |g| g['name'] }
    assert_equal groups.sort, entries.map { |a| a['subcategory'] }.uniq.sort
    html = File.join(ROOT, 'sketchup-site-design-pro', 'src', 'pb_site_design_pro', 'sketchup', 'ui', 'html')
    entries.each { |a| assert File.file?(File.expand_path(a['preview'], html)), "nema slike za #{a['sign']}" }
    assert_equal 2, entries.find { |a| a['sign'] == 'krivina-nalijevo' }['inModel']
    # the other models are still there
    assert_equal lib.index_data['assets'].length + signs.length, index['assets'].length
  end

  def test_model_path_only_for_a_chosen_known_sign
    g = lib.default_geometry(TrafficSigns::TYPE_ID, [0.0, 0.0, 0.0], 0.0)
    chosen = lib.element(TrafficSigns::TYPE_ID, params: { 'signCode' => 'obavezno-zaustavljanje-stop' }, geometry: g)
    assert_equal File.join(TrafficSigns.dir, 'obavezno-zaustavljanje-stop.skp'), TrafficSigns.model_path(chosen)
    assert_nil TrafficSigns.model_path(lib.element(TrafficSigns::TYPE_ID, params: { 'signCode' => 'none' }, geometry: g))
    assert_nil TrafficSigns.model_path(lib.element(TrafficSigns::TYPE_ID, geometry: g))
    assert_nil TrafficSigns.model_path(lib.element(TrafficSigns::TYPE_ID, params: { 'signCode' => '../../x' }, geometry: g))
    assert_nil TrafficSigns.model_path(lib.element('furniture.bench', params: { 'signCode' => 'obavezno-zaustavljanje-stop' }, geometry: lib.default_geometry('furniture.bench', [0.0, 0.0, 0.0], 0.0)))
  end

  def test_inserting_a_sign_places_its_own_model
    model = Sketchup::Model.new
    Sketchup.active_model = model
    AssetInsert.instance_variable_set(:@library, lib)
    g = lib.default_geometry(TrafficSigns::TYPE_ID, [4.0, 2.0, 0.0], 0.5)
    ent = AssetInsert.build(model, lib.element(TrafficSigns::TYPE_ID, params: { 'signCode' => 'krivina-nalijevo' }, geometry: g), model.entities)
    assert_kind_of Sketchup::ComponentInstance, ent
    assert_equal 'krivina-nalijevo', ent.definition.name
    assert_equal TrafficSigns::TYPE_ID, ent.get_attribute(DICT, 'type')
    assert Editing.managed?(ent)
  end
end
